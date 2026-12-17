using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using StackExchange.Redis;

namespace SchoolERP.API.Infrastructure;

/// <summary>
/// Response headers for every API answer. JSON never needs to run script or be framed, so the policy is closed.
/// Pages that set their own Content-Security-Policy (the hosted payment checkout) keep it.
/// </summary>
public sealed class SecurityHeaders(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        ctx.Response.OnStarting(() =>
        {
            var h = ctx.Response.Headers;
            h["X-Content-Type-Options"] = "nosniff";
            h["Referrer-Policy"] = "no-referrer";
            h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(self)";
            h["Cross-Origin-Opener-Policy"] = "same-origin";
            if (!h.ContainsKey("X-Frame-Options")) h["X-Frame-Options"] = "DENY";
            if (!h.ContainsKey("Content-Security-Policy") && !ctx.Request.Path.StartsWithSegments("/swagger"))
                h["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            // Personal data must not sit in shared or browser caches unless an endpoint says otherwise.
            if (!h.ContainsKey("Cache-Control")) h["Cache-Control"] = "no-store";
            h.Remove("Server");
            h.Remove("X-Powered-By");
            return Task.CompletedTask;
        });
        await next(ctx);
    }
}

/// <summary>
/// Refuses to start in Production with development keys, demo data or simulators switched on.
/// Staging and other environments get the same findings as warnings.
/// </summary>
public static class ProductionSafetyCheck
{
    private static readonly string[] DevMarkers = ["dev-only", "change-me", "changeme", "example", "secret", "password"];

    public static IReadOnlyList<string> Findings(IConfiguration c)
    {
        var f = new List<string>();
        void Key(string path)
        {
            var v = c[path] ?? "";
            if (Encoding.UTF8.GetByteCount(v) < 32) f.Add($"{path} must be at least 32 bytes (set it from the secret store).");
            else if (DevMarkers.Any(m => v.Contains(m, StringComparison.OrdinalIgnoreCase))) f.Add($"{path} looks like a development or sample value.");
        }
        Key("Jwt:SigningKey");
        Key("Security:TokenHashKey");
        if (c["Jwt:SigningKey"] is { Length: > 0 } a && a == c["Security:TokenHashKey"]) f.Add("Jwt:SigningKey and Security:TokenHashKey must be different keys.");

        if (c.GetValue("Seed:DemoSchool", false)) f.Add("Seed:DemoSchool creates demo users with a shared password.");
        if (c.GetValue("Seed:Enabled", false) && c["Seed:SuperAdminPassword"] is { } p && (p.Length < 12 || p == "SuperAdmin@2026"))
            f.Add("Seed:SuperAdminPassword is weak or the documented default.");
        if (c.GetValue("Notifications:LogOtps", false)) f.Add("Notifications:LogOtps writes sign-in codes to the logs.");
        if (c.GetValue("Payments:Simulator:Enabled", false)) f.Add("Payments:Simulator:Enabled accepts fake payments.");
        if (c.GetValue("Notifications:Simulator:Enabled", false)) f.Add("Notifications:Simulator:Enabled keeps SMS/e-mail in a local outbox instead of sending.");
        if (c.GetValue("Transport:Simulator:Enabled", false)) f.Add("Transport:Simulator:Enabled moves buses with fake GPS.");
        if ((c.GetConnectionString("Postgres") ?? "").Contains("Password=postgres", StringComparison.OrdinalIgnoreCase)) f.Add("The database password is the default 'postgres'.");
        if (!c.GetValue("Database:RowLevelSecurity:Enabled", true)) f.Add("Database:RowLevelSecurity:Enabled is off.");
        foreach (var o in c.GetSection("Cors:Origins").Get<string[]>() ?? [])
            if (o.Contains("localhost", StringComparison.OrdinalIgnoreCase) || o.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                f.Add($"Cors:Origins contains a non-HTTPS or local origin ({o}).");
        if ((c["Payments:PublicBaseUrl"] ?? "").StartsWith("http://", StringComparison.OrdinalIgnoreCase)) f.Add("Payments:PublicBaseUrl must use HTTPS.");
        return f;
    }

    public static void Enforce(IConfiguration c, IHostEnvironment env, ILogger log)
    {
        if (env.IsDevelopment()) return;
        var findings = Findings(c);
        if (findings.Count == 0) return;
        if (env.IsProduction() && !c.GetValue("Security:AllowUnsafeConfiguration", false))
            throw new InvalidOperationException("Unsafe production configuration:\n - " + string.Join("\n - ", findings));
        foreach (var x in findings) log.LogWarning("Configuration: {Finding}", x);
    }
}

/// <summary>Small shared cache for expensive read models (the office dashboard). Redis when configured, else in-process.</summary>
public interface IReadModelCache
{
    Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<Task<T>> create);
}

public sealed class MemoryReadModelCache(IMemoryCache cache) : IReadModelCache
{
    public async Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<Task<T>> create) =>
        (await cache.GetOrCreateAsync($"rm:{key}", e => { e.AbsoluteExpirationRelativeToNow = ttl; return create(); }))!;
}

public sealed class RedisReadModelCache(IConnectionMultiplexer redis, ILogger<RedisReadModelCache> log) : IReadModelCache
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public async Task<T> GetOrCreateAsync<T>(string key, TimeSpan ttl, Func<Task<T>> create)
    {
        if (!redis.IsConnected) return await create();
        var k = (RedisKey)$"erp:rm:{key}";
        try
        {
            var hit = await redis.GetDatabase().StringGetAsync(k);
            if (hit.HasValue && JsonSerializer.Deserialize<T>(hit.ToString(), Json) is { } v) return v;
        }
        catch (Exception ex) when (ex is RedisException or JsonException) { log.LogWarning(ex, "Read-model cache miss on error"); }
        var value = await create();
        try { await redis.GetDatabase().StringSetAsync(k, JsonSerializer.Serialize(value, Json), ttl); }
        catch (RedisException ex) { log.LogWarning(ex, "Could not cache {Key}", key); }
        return value;
    }
}

public static class CacheKeys
{
    /// <summary>Stable short hash of a permission set: users with the same grants share one cached dashboard.</summary>
    public static string Grants(IEnumerable<string> permissions) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join(',', permissions.Order(StringComparer.Ordinal)))))[..16];
}
