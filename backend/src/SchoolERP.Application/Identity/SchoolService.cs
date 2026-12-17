using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Identity;

/// <summary>Platform-level school onboarding. Only callable by a Super Admin (enforced at the API).</summary>
public sealed class SchoolService(IAppDbContext db, IPasswordHasherService passwords, ISecretHasher secrets, ICurrentUser caller)
{
    public async Task<CreateSchoolResponse> CreateAsync(CreateSchoolRequest req, CancellationToken ct)
    {
        if (!caller.IsSuperAdmin) throw new ForbiddenException();

        var code = req.Code.Trim().ToUpperInvariant();
        if (await db.Schools.IgnoreQueryFilters().AnyAsync(s => s.Code == code, ct))
            throw new ConflictException($"School code '{code}' is already in use.");

        var school = new School
        {
            Code = code, Name = req.Name.Trim(), Board = req.Board, AffiliationNumber = req.AffiliationNumber,
            AddressLine1 = req.AddressLine1, AddressLine2 = req.AddressLine2, City = req.City, State = req.State,
            PostalCode = req.PostalCode, Phone = req.Phone, Email = req.Email.Trim()
        };
        db.Schools.Add(school);
        db.Branches.Add(new Branch { SchoolId = school.Id, Code = "MAIN", Name = "Main Campus", IsMain = true });

        // System roles with default permissions.
        var permissionIds = await db.Permissions.ToDictionaryAsync(p => p.Code, p => p.Id, ct);
        if (permissionIds.Count == 0) throw new BusinessRuleException("Permission catalogue is not seeded.");

        Role? adminRole = null;
        foreach (var sr in Enum.GetValues<SystemRole>().Where(r => r != SystemRole.SuperAdmin))
        {
            var name = PermissionCatalog.RoleName(sr);
            var role = new Role
            {
                SchoolId = school.Id, Name = name, NormalizedName = name.ToUpperInvariant(), IsSystem = true, SystemRole = sr,
                Description = $"Built-in {name} role"
            };
            db.Roles.Add(role);
            foreach (var codeGrant in PermissionCatalog.DefaultGrants(sr))
                db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permissionIds[codeGrant] });
            if (sr == SystemRole.SchoolAdmin) adminRole = role;
        }

        var mustSet = string.IsNullOrEmpty(req.AdminPassword);
        var email = string.IsNullOrWhiteSpace(req.AdminEmail) ? null : req.AdminEmail.Trim();
        var admin = new User
        {
            SchoolId = school.Id, FullName = req.AdminFullName.Trim(),
            Email = email, NormalizedEmail = Identifiers.NormalizeEmail(email),
            Mobile = Identifiers.NormalizeMobile(req.AdminMobile),
            PasswordHash = passwords.Hash(mustSet ? secrets.NewRandomToken() : req.AdminPassword!),
            MustSetPassword = mustSet
        };
        db.Users.Add(admin);
        db.UserRoles.Add(new UserRole { SchoolId = school.Id, UserId = admin.Id, RoleId = adminRole!.Id });

        // Board-appropriate default grading scale, editable later.
        var preset = Configuration.GradePresets.ForBoard(req.Board);
        db.GradeConfigurations.Add(new GradeConfiguration
        {
            SchoolId = school.Id, Name = preset.Name, Board = preset.Board, IsDefault = true,
            BandsJson = Configuration.GradingService.Serialize(preset.Bands)
        });

        // Common Indian school leave types; the school edits quotas or adds its own.
        foreach (var lt in DefaultLeaveTypes) { lt.SchoolId = school.Id; db.LeaveTypes.Add(lt); }

        await db.SaveChangesAsync(ct);
        return new CreateSchoolResponse(ToSummary(school), admin.Id, mustSet);
    }

    public async Task<PagedResult<SchoolSummary>> ListAsync(PageQuery q, CancellationToken ct)
    {
        if (!caller.IsSuperAdmin) throw new ForbiddenException();
        var query = db.Schools.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            query = query.Where(x => x.Name.ToLower().Contains(s) || x.Code.ToLower().Contains(s) || x.City.ToLower().Contains(s));
        }
        var total = await query.CountAsync(ct);
        var items = await query.OrderBy(x => x.Name).Skip(q.Skip).Take(q.PageSize).ToListAsync(ct);
        return new PagedResult<SchoolSummary>(items.Select(ToSummary).ToList(), q.Page, q.PageSize, total);
    }

    public async Task SetActiveAsync(Guid schoolId, bool active, CancellationToken ct)
    {
        if (!caller.IsSuperAdmin) throw new ForbiddenException();
        var school = await db.Schools.FirstOrDefaultAsync(s => s.Id == schoolId, ct) ?? throw new NotFoundException("School");
        school.IsActive = active;
        await db.SaveChangesAsync(ct);
    }

    private static IEnumerable<LeaveType> DefaultLeaveTypes =>
    [
        new() { Code = "CL", Name = "Casual Leave", AnnualQuota = 12, IsPaid = true, AllowHalfDay = true },
        new() { Code = "SL", Name = "Sick Leave", AnnualQuota = 10, IsPaid = true, AllowHalfDay = true },
        new() { Code = "EL", Name = "Earned Leave", AnnualQuota = 15, IsPaid = true, AllowHalfDay = false },
        new() { Code = "LWP", Name = "Leave Without Pay", AnnualQuota = null, IsPaid = false, AllowHalfDay = true },
    ];

    private static SchoolSummary ToSummary(School s) => new(s.Id, s.Code, s.Name, s.Board, s.City, s.State, s.IsActive, s.CreatedAt);
}

/// <summary>Keeps the Permissions table in sync with PermissionCatalog (adds new codes, updates text).</summary>
public sealed class PermissionSeeder(IAppDbContext db)
{
    public async Task SeedAsync(CancellationToken ct)
    {
        var existing = await db.Permissions.ToDictionaryAsync(p => p.Code, ct);
        foreach (var e in PermissionCatalog.All)
        {
            if (existing.TryGetValue(e.Code, out var p)) { p.Module = e.Module; p.Description = e.Description; }
            else db.Permissions.Add(new Permission { Code = e.Code, Module = e.Module, Description = e.Description });
        }
        await db.SaveChangesAsync(ct);
    }
}
