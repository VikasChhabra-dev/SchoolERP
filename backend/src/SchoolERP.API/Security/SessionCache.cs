using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using SchoolERP.Application.Common;
using SchoolERP.Infrastructure.Persistence;
using StackExchange.Redis;

namespace SchoolERP.API.Security;

/// <summary>What every authenticated request is checked against: the user's security stamp and their live sessions.</summary>
public sealed record SessionState(string Stamp, Guid[] Sessions);

/// <summary>
/// Short-lived cache of <see cref="SessionState"/> per user (60 s). In-process by default; Redis when
/// ConnectionStrings:Redis is set, so every API instance sees a revocation at once.
/// </summary>
public interface ISessionStateCache : ISessionInvalidator
{
    Task<SessionState?> GetAsync(Guid userId, Func<Task<SessionState?>> load);
}

public static class SessionStateLoader
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    public static async Task<SessionState?> LoadAsync(AppDbContext db, Guid userId, DateTime now)
    {
        var stamp = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.Id == userId && !u.IsDeleted && u.IsActive).Select(u => u.SecurityStamp).FirstOrDefaultAsync();
        if (stamp is null) return null;
        var sessions = await db.RefreshTokens.IgnoreQueryFilters().AsNoTracking()
            .Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .Select(t => t.FamilyId).Distinct().ToArrayAsync();
        return new SessionState(stamp, sessions);
    }

    /// <summary>Tokens issued before Phase 16 carry no "sid"; they are still bound by the stamp.</summary>
    public static bool Accepts(SessionState? state, string stamp, Guid? sid) =>
        state is not null && state.Stamp == stamp && (sid is null || state.Sessions.Contains(sid.Value));
}

public sealed class MemorySessionCache(IMemoryCache cache) : ISessionStateCache
{
    public static string Key(Guid userId) => $"user-session:{userId}";

    public async Task<SessionState?> GetAsync(Guid userId, Func<Task<SessionState?>> load) =>
        await cache.GetOrCreateAsync(Key(userId), async e =>
        {
            e.AbsoluteExpirationRelativeToNow = SessionStateLoader.Lifetime;
            return await load();
        });

    public void Invalidate(Guid userId) => cache.Remove(Key(userId));
}

public sealed class RedisSessionCache(IConnectionMultiplexer redis, ILogger<RedisSessionCache> log) : ISessionStateCache
{
    private static RedisKey Key(Guid userId) => $"erp:session:{userId}";

    public async Task<SessionState?> GetAsync(Guid userId, Func<Task<SessionState?>> load)
    {
        if (!redis.IsConnected) return await load();      // never make a request wait on a Redis outage
        var db = redis.GetDatabase();
        try
        {
            var hit = await db.StringGetAsync(Key(userId));
            if (hit.HasValue) return JsonSerializer.Deserialize<SessionState>(hit.ToString());
        }
        catch (RedisException ex) { log.LogWarning(ex, "Redis unavailable; checking the session against the database"); return await load(); }

        var state = await load();
        if (state is not null)
        {
            try { await db.StringSetAsync(Key(userId), JsonSerializer.Serialize(state), SessionStateLoader.Lifetime); }
            catch (RedisException ex) { log.LogWarning(ex, "Could not cache session state"); }
        }
        return state;
    }

    public void Invalidate(Guid userId)
    {
        if (!redis.IsConnected) { log.LogWarning("Redis is down; cached session for {UserId} expires within a minute", userId); return; }
        try { redis.GetDatabase().KeyDelete(Key(userId)); }
        catch (RedisException ex) { log.LogError(ex, "Could not drop cached session for {UserId}; it expires within a minute", userId); }
    }
}
