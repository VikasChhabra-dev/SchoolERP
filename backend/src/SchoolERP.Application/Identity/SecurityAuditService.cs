using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;

namespace SchoolERP.Application.Identity;

public sealed record AuditQuery : PageQuery
{
    public string? EntityType { get; init; }
    public string? Action { get; init; }
    public Guid? UserId { get; init; }
    public string? EntityId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}

public sealed record SignInQuery : PageQuery
{
    public bool? Succeeded { get; init; }
    public Guid? UserId { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
}

public sealed record AuditItem(Guid Id, DateTime At, string Action, string EntityType, string EntityId,
    Guid? UserId, string? UserName, string? Changes, string? IpAddress);

public sealed record SignInItem(DateTime At, Guid? UserId, string? UserName, string Identifier, bool Succeeded,
    string? FailureReason, string? IpAddress, string? UserAgent);

/// <summary>Sign-in summary for the security page: the last 7 days at a glance.</summary>
public sealed record SecurityOverview(int SignIns7d, int FailedSignIns7d, int LockedOut7d, int UsersWithTwoFactor,
    int UsersNeedingTwoFactor, int ActiveUsers, IReadOnlyList<string> AuditEntityTypes);

/// <summary>Read-only views of the audit trail and sign-in history for the current school (audit.read).</summary>
public sealed class SecurityAuditService(IAppDbContext db, ICurrentTenant tenant, IClock clock)
{
    private Guid School => tenant.SchoolId ?? throw new ForbiddenException("Choose a school first.");

    public async Task<PagedResult<AuditItem>> AuditAsync(AuditQuery q, CancellationToken ct)
    {
        var school = School;
        var query = db.AuditLogs.AsNoTracking().Where(a => a.SchoolId == school);
        if (!string.IsNullOrWhiteSpace(q.EntityType)) query = query.Where(a => a.EntityType == q.EntityType);
        if (!string.IsNullOrWhiteSpace(q.Action)) query = query.Where(a => a.Action == q.Action);
        if (!string.IsNullOrWhiteSpace(q.EntityId)) query = query.Where(a => a.EntityId == q.EntityId.Trim());
        if (q.UserId is { } uid) query = query.Where(a => a.UserId == uid);
        if (q.From is { } f) { var from = f.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddMinutes(-330); query = query.Where(a => a.CreatedAt >= from); }
        if (q.To is { } t) { var to = t.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddMinutes(-330); query = query.Where(a => a.CreatedAt < to); }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(a => a.CreatedAt).Skip(q.Skip).Take(q.PageSize)
            .Select(a => new { a.Id, a.CreatedAt, a.Action, a.EntityType, a.EntityId, a.UserId, a.ChangesJson, a.IpAddress }).ToListAsync(ct);
        var names = await NamesAsync(rows.Select(r => r.UserId), ct);
        return new PagedResult<AuditItem>(rows.Select(r => new AuditItem(r.Id, r.CreatedAt, r.Action, r.EntityType, r.EntityId, r.UserId,
            r.UserId is { } u ? names.GetValueOrDefault(u) : null, r.ChangesJson, r.IpAddress)).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<PagedResult<SignInItem>> SignInsAsync(SignInQuery q, CancellationToken ct)
    {
        var users = db.Users.AsNoTracking();     // school-filtered
        var query = db.LoginHistories.AsNoTracking().Where(h => h.UserId != null && users.Any(u => u.Id == h.UserId));
        if (q.Succeeded is { } ok) query = query.Where(h => h.Succeeded == ok);
        if (q.UserId is { } uid) query = query.Where(h => h.UserId == uid);
        if (q.From is { } f) { var from = f.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddMinutes(-330); query = query.Where(h => h.CreatedAt >= from); }
        if (q.To is { } t) { var to = t.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddMinutes(-330); query = query.Where(h => h.CreatedAt < to); }
        if (!string.IsNullOrWhiteSpace(q.Search)) { var s = q.Search.Trim().ToLower(); query = query.Where(h => h.Identifier.ToLower().Contains(s)); }

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(h => h.CreatedAt).Skip(q.Skip).Take(q.PageSize).ToListAsync(ct);
        var names = await NamesAsync(rows.Select(r => r.UserId), ct);
        return new PagedResult<SignInItem>(rows.Select(h => new SignInItem(h.CreatedAt, h.UserId, h.UserId is { } u ? names.GetValueOrDefault(u) : null,
            h.Identifier, h.Succeeded, h.FailureReason, h.IpAddress, h.UserAgent)).ToList(), q.Page, q.PageSize, total);
    }

    public async Task<SecurityOverview> OverviewAsync(Auth.SecuritySettings settings, CancellationToken ct)
    {
        var school = School;
        var since = clock.UtcNow.AddDays(-7);
        var users = db.Users.AsNoTracking();
        var history = db.LoginHistories.AsNoTracking().Where(h => h.CreatedAt >= since && h.UserId != null && users.Any(u => u.Id == h.UserId));
        var signIns = await history.CountAsync(h => h.Succeeded, ct);
        var failed = await history.CountAsync(h => !h.Succeeded, ct);
        var locked = await history.CountAsync(h => h.FailureReason == "locked_out", ct);
        var active = await users.CountAsync(u => u.IsActive, ct);
        var withTwoFactor = await users.CountAsync(u => u.IsActive && u.TwoFactorEnabled, ct);
        var required = settings.TwoFactorRoles.Count == 0 ? 0 : await users.CountAsync(u => u.IsActive && !u.TwoFactorEnabled
            && u.UserRoles.Any(ur => ur.Role.SystemRole != null && settings.TwoFactorRoles.Contains(ur.Role.SystemRole.Value)), ct);
        var types = await db.AuditLogs.AsNoTracking().Where(a => a.SchoolId == school).Select(a => a.EntityType).Distinct().OrderBy(x => x).ToListAsync(ct);
        return new SecurityOverview(signIns, failed, locked, withTwoFactor, required, active, types);
    }

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.OfType<Guid>().Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => list.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }
}
