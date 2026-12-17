using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Identity;

/// <summary>Configurable roles per school (spec §3: "Permissions must be configurable").</summary>
public sealed class RoleService(IAppDbContext db, ICurrentUser caller)
{
    public IReadOnlyList<PermissionItem> Catalog() =>
        PermissionCatalog.All.Select(p => new PermissionItem(p.Code, p.Module, p.Description)).ToList();

    public async Task<IReadOnlyList<RoleItem>> ListAsync(CancellationToken ct) =>
        await db.Roles.AsNoTracking().OrderBy(r => r.IsSystem ? 0 : 1).ThenBy(r => r.Name)
            .Select(r => new RoleItem(r.Id, r.Name, r.Description, r.IsSystem, r.SystemRole,
                db.UserRoles.Count(ur => ur.RoleId == r.Id),
                r.RolePermissions.Select(rp => rp.Permission.Code).OrderBy(c => c).ToList()))
            .ToListAsync(ct);

    public async Task<RoleItem> GetAsync(Guid id, CancellationToken ct) =>
        (await ListAsync(ct)).FirstOrDefault(r => r.Id == id) ?? throw new NotFoundException("Role");

    public async Task<RoleItem> CreateAsync(CreateRoleRequest req, CancellationToken ct)
    {
        var name = req.Name.Trim();
        if (await db.Roles.AnyAsync(r => r.NormalizedName == name.ToUpperInvariant(), ct))
            throw new ConflictException($"A role named '{name}' already exists.");

        var perms = await ResolveGrantablePermissionsAsync(req.Permissions, ct);
        var role = new Role { Name = name, NormalizedName = name.ToUpperInvariant(), Description = req.Description };
        db.Roles.Add(role);
        foreach (var p in perms) db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = p.Id });
        await db.SaveChangesAsync(ct);
        return await GetAsync(role.Id, ct);
    }

    public async Task<RoleItem> UpdateAsync(Guid id, UpdateRoleRequest req, CancellationToken ct)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Role");
        if (role.IsSystem && req.Name.Trim() != role.Name) throw new BusinessRuleException("Built-in roles cannot be renamed.");
        var name = req.Name.Trim();
        if (await db.Roles.AnyAsync(r => r.Id != id && r.NormalizedName == name.ToUpperInvariant(), ct))
            throw new ConflictException($"A role named '{name}' already exists.");
        role.Name = name;
        role.NormalizedName = name.ToUpperInvariant();
        role.Description = req.Description;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<RoleItem> SetPermissionsAsync(Guid id, SetRolePermissionsRequest req, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.RolePermissions).ThenInclude(rp => rp.Permission)
                       .FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Role");
        if (role.SystemRole == SystemRole.SchoolAdmin)
            throw new BusinessRuleException("The School Admin role always has every permission and cannot be edited.");

        var wanted = await ResolveGrantablePermissionsAsync(req.Permissions, ct);
        var wantedIds = wanted.Select(p => p.Id).ToHashSet();

        // Removing a permission also requires holding it.
        var removed = role.RolePermissions.Where(rp => !wantedIds.Contains(rp.PermissionId)).ToList();
        EnsureCallerHolds(removed.Select(rp => rp.Permission.Code));

        foreach (var rp in removed) db.RolePermissions.Remove(rp);
        foreach (var p in wanted.Where(p => role.RolePermissions.All(rp => rp.PermissionId != p.Id)))
            db.RolePermissions.Add(new RolePermission { RoleId = id, PermissionId = p.Id });

        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var role = await db.Roles.Include(r => r.RolePermissions).FirstOrDefaultAsync(r => r.Id == id, ct)
                   ?? throw new NotFoundException("Role");
        if (role.IsSystem) throw new BusinessRuleException("Built-in roles cannot be deleted.");
        if (await db.UserRoles.AnyAsync(ur => ur.RoleId == id, ct))
            throw new BusinessRuleException("Remove this role from all users before deleting it.");
        foreach (var rp in role.RolePermissions) db.RolePermissions.Remove(rp);
        db.Roles.Remove(role);
        await db.SaveChangesAsync(ct);
    }

    private async Task<List<Permission>> ResolveGrantablePermissionsAsync(IReadOnlyCollection<string> codes, CancellationToken ct)
    {
        var wanted = codes.Select(c => c.Trim()).Distinct().ToList();
        var perms = await db.Permissions.Where(p => wanted.Contains(p.Code)).ToListAsync(ct);
        var unknown = wanted.Except(perms.Select(p => p.Code)).ToList();
        if (unknown.Count > 0) throw new BusinessRuleException($"Unknown permissions: {string.Join(", ", unknown)}.");
        EnsureCallerHolds(wanted);
        return perms;
    }

    private void EnsureCallerHolds(IEnumerable<string> codes)
    {
        if (caller.IsSuperAdmin) return;
        var missing = codes.Where(c => !caller.Permissions.Contains(c)).ToList();
        if (missing.Count > 0)
            throw new ForbiddenException($"You cannot grant or remove permissions you don't have: {string.Join(", ", missing)}.");
    }
}
