using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Identity;

/// <summary>
/// School-level user management. Users are already filtered to the caller's school by the
/// DbContext query filter; every write is additionally guarded by the auditing interceptor.
/// </summary>
public sealed class UserService(IAppDbContext db, IPasswordHasherService passwords, ISecretHasher secrets,
    ICurrentUser caller, ICurrentTenant tenant, IClock clock, ISessionInvalidator sessions)
{
    public async Task<PagedResult<UserListItem>> ListAsync(UserListQuery q, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            query = query.Where(u => u.FullName.ToLower().Contains(s)
                                     || (u.Email != null && u.Email.ToLower().Contains(s))
                                     || (u.Mobile != null && u.Mobile.Contains(s)));
        }
        if (q.IsActive is not null) query = query.Where(u => u.IsActive == q.IsActive);
        if (q.RoleId is not null) query = query.Where(u => u.UserRoles.Any(r => r.RoleId == q.RoleId));

        query = q.Sort switch
        {
            "-name" => query.OrderByDescending(u => u.FullName),
            "lastLogin" => query.OrderBy(u => u.LastLoginAt),
            "-lastLogin" => query.OrderByDescending(u => u.LastLoginAt),
            "-createdAt" => query.OrderByDescending(u => u.CreatedAt),
            _ => query.OrderBy(u => u.FullName)
        };

        var now = clock.UtcNow;
        var total = await query.CountAsync(ct);
        var items = await query.Skip(q.Skip).Take(q.PageSize)
            .Select(u => new UserListItem(u.Id, u.FullName, u.Email, u.Mobile, u.IsActive,
                u.LockoutEndsAt != null && u.LockoutEndsAt > now, u.LastLoginAt,
                u.UserRoles.Select(r => new RoleRef(r.RoleId, r.Role.Name, r.Role.SystemRole)).ToList(), u.TwoFactorEnabled))
            .ToListAsync(ct);
        return new PagedResult<UserListItem>(items, q.Page, q.PageSize, total);
    }

    public async Task<UserDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var u = await db.Users.AsNoTracking().Include(x => x.UserRoles).ThenInclude(r => r.Role)
                    .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("User");
        return ToDetail(u);
    }

    public async Task<UserDetail> CreateAsync(CreateUserRequest req, CancellationToken ct)
    {
        var schoolId = tenant.SchoolId ?? throw new ForbiddenException("No school context.");
        var (email, normEmail, mobile) = Normalize(req.Email, req.Mobile);
        await EnsureUniqueAsync(null, normEmail, mobile, ct);
        var roles = await LoadAssignableRolesAsync(req.RoleIds, ct);

        var mustSet = string.IsNullOrEmpty(req.InitialPassword);
        var user = new User
        {
            SchoolId = schoolId, FullName = req.FullName.Trim(), Email = email, NormalizedEmail = normEmail, Mobile = mobile,
            PasswordHash = passwords.Hash(mustSet ? secrets.NewRandomToken() : req.InitialPassword!),
            MustSetPassword = mustSet, PreferredLanguage = req.PreferredLanguage ?? "en"
        };
        db.Users.Add(user);
        foreach (var r in roles) db.UserRoles.Add(new UserRole { UserId = user.Id, RoleId = r.Id });
        await db.SaveChangesAsync(ct);
        return await GetAsync(user.Id, ct);
    }

    public async Task<UserDetail> UpdateAsync(Guid id, UpdateUserRequest req, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("User");
        var (email, normEmail, mobile) = Normalize(req.Email, req.Mobile);
        await EnsureUniqueAsync(id, normEmail, mobile, ct);

        if (user.NormalizedEmail != normEmail) user.EmailVerified = false;
        if (user.Mobile != mobile) user.MobileVerified = false;
        user.FullName = req.FullName.Trim();
        user.Email = email;
        user.NormalizedEmail = normEmail;
        user.Mobile = mobile;
        if (req.PreferredLanguage is not null) user.PreferredLanguage = req.PreferredLanguage;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<UserDetail> SetRolesAsync(Guid id, SetUserRolesRequest req, CancellationToken ct)
    {
        if (id == caller.UserId) throw new BusinessRuleException("You cannot change your own roles.");
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == id, ct)
                   ?? throw new NotFoundException("User");
        var roles = await LoadAssignableRolesAsync(req.RoleIds, ct);
        // Removing a role also needs the caller to hold its permissions, otherwise a junior admin could strip a senior one.
        await LoadAssignableRolesAsync(user.UserRoles.Select(r => r.RoleId).ToList(), ct);

        var wanted = roles.Select(r => r.Id).ToHashSet();
        foreach (var ur in user.UserRoles.Where(ur => !wanted.Contains(ur.RoleId)).ToList()) db.UserRoles.Remove(ur);
        foreach (var rid in wanted.Where(rid => user.UserRoles.All(ur => ur.RoleId != rid)))
            db.UserRoles.Add(new UserRole { UserId = id, RoleId = rid });

        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await RevokeSessionsAsync(id, ct);       // new grants take effect at next sign-in
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(id);
        return await GetAsync(id, ct);
    }

    /// <summary>Adds one role to an existing user (escalation rules apply). Used when a parent login is created for a staff member.</summary>
    public async Task AddRoleAsync(Guid id, Guid roleId, CancellationToken ct)
    {
        var user = await db.Users.Include(u => u.UserRoles).FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("User");
        if (user.UserRoles.Any(r => r.RoleId == roleId)) return;
        await LoadAssignableRolesAsync([roleId], ct);
        db.UserRoles.Add(new UserRole { UserId = id, RoleId = roleId });
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(id);
    }

    public async Task SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        if (id == caller.UserId) throw new BusinessRuleException("You cannot activate or deactivate your own account.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("User");
        user.IsActive = active;
        if (active)
        {
            user.FailedLoginCount = 0;
            user.LockoutEndsAt = null;
        }
        else
        {
            user.SecurityStamp = Guid.NewGuid().ToString("N");
            await RevokeSessionsAsync(id, ct);
        }
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(id);
    }

    /// <summary>Ends all of a user's sessions now; their next request asks them to sign in again.</summary>
    public async Task SignOutEverywhereAsync(Guid id, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct) ?? throw new NotFoundException("User");
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await RevokeSessionsAsync(id, ct);
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(id);
    }

    public async Task<PagedResult<LoginHistoryItem>> LoginHistoryAsync(Guid id, PageQuery q, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == id, ct)) throw new NotFoundException("User");
        var query = db.LoginHistories.AsNoTracking().Where(h => h.UserId == id);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByDescending(h => h.CreatedAt).Skip(q.Skip).Take(q.PageSize)
            .Select(h => new LoginHistoryItem(h.CreatedAt, h.Succeeded, h.FailureReason, h.IpAddress, h.UserAgent))
            .ToListAsync(ct);
        return new PagedResult<LoginHistoryItem>(items, q.Page, q.PageSize, total);
    }

    // ---------- helpers ----------

    private static (string? email, string? normEmail, string? mobile) Normalize(string? email, string? mobile)
    {
        var e = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        return (e, Identifiers.NormalizeEmail(e), Identifiers.NormalizeMobile(mobile));
    }

    private async Task EnsureUniqueAsync(Guid? selfId, string? normEmail, string? mobile, CancellationToken ct)
    {
        // Include soft-deleted rows of this school: the DB unique index covers them too.
        var schoolId = tenant.SchoolId;
        var users = db.Users.IgnoreQueryFilters().Where(u => u.SchoolId == schoolId && u.Id != selfId);
        if (normEmail is not null && await users.AnyAsync(u => u.NormalizedEmail == normEmail, ct))
            throw new ConflictException("Another user in this school already uses this email.");
        if (mobile is not null && await users.AnyAsync(u => u.Mobile == mobile, ct))
            throw new ConflictException("Another user in this school already uses this mobile number.");
    }

    /// <summary>
    /// Roles must exist in this school, and (privilege-escalation guard) the caller must already hold
    /// every permission a role grants. Super Admins are exempt.
    /// </summary>
    private async Task<List<Role>> LoadAssignableRolesAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct)
    {
        var ids = roleIds.Distinct().ToList();
        var roles = await db.Roles.Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
            .Where(r => ids.Contains(r.Id)).ToListAsync(ct);
        if (roles.Count != ids.Count) throw new BusinessRuleException("One or more roles do not exist in this school.");

        if (!caller.IsSuperAdmin)
        {
            var mine = caller.Permissions.ToHashSet();
            var missing = roles.SelectMany(r => r.RolePermissions.Select(rp => rp.Permission.Code)).Where(c => !mine.Contains(c)).Distinct().ToList();
            if (missing.Count > 0)
                throw new ForbiddenException($"You cannot assign a role with permissions you don't have: {string.Join(", ", missing)}.");
        }
        return roles;
    }

    private async Task RevokeSessionsAsync(Guid userId, CancellationToken ct)
    {
        var active = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in active) t.RevokedAt = clock.UtcNow;
    }

    private UserDetail ToDetail(User u) => new(u.Id, u.FullName, u.Email, u.Mobile, u.IsActive,
        u.LockoutEndsAt > clock.UtcNow, u.MustSetPassword, u.EmailVerified, u.MobileVerified, u.PreferredLanguage,
        u.LastLoginAt, u.CreatedAt, u.UserRoles.Select(r => new RoleRef(r.RoleId, r.Role.Name, r.Role.SystemRole)).ToList(), u.TwoFactorEnabled);
}
