using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Identity;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.People;

/// <summary>Parents and guardians. One parent record per mobile number, so siblings are linked automatically.</summary>
public sealed class ParentService(IAppDbContext db, StudentAccessService access, LoginProvisioningService logins)
{
    public sealed record ResolvedParent(Parent Parent, bool Created, string Relationship, bool IsPrimary, bool CanPayFees);

    public async Task<PagedResult<ParentListItem>> ListAsync(PageQuery q, CancellationToken ct)
    {
        var query = db.Parents.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var t = q.Search.Trim().ToLower();
            query = query.Where(p => p.FullName.ToLower().Contains(t) || p.Mobile.Contains(t) || (p.Email != null && p.Email.ToLower().Contains(t))
                                     || p.Children.Any(c => (c.Student.FirstName + " " + (c.Student.LastName ?? "")).ToLower().Contains(t)));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(p => p.FullName).Skip(q.Skip).Take(q.PageSize)
            .Select(p => new { p.Id, p.FullName, p.Mobile, p.Email, HasLogin = p.UserId != null,
                Children = p.Children.Select(c => c.Student.FirstName + (c.Student.LastName != null ? " " + c.Student.LastName : "")).ToList() })
            .ToListAsync(ct);
        return new PagedResult<ParentListItem>(rows.Select(r => new ParentListItem(r.Id, r.FullName, r.Mobile, r.Email, r.Children, r.HasLogin)).ToList(),
            q.Page, q.PageSize, total);
    }

    public async Task<ParentDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var p = await db.Parents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Parent");
        var current = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var children = await db.ParentStudentMappings.AsNoTracking().Where(m => m.ParentId == id)
            .Select(m => new
            {
                m.StudentId, m.Student.FirstName, m.Student.LastName, m.Student.AdmissionNumber, m.Relationship, m.IsPrimaryContact, m.CanPayFees, m.Student.Status,
                E = m.Student.Enrollments.Where(e => e.AcademicSessionId == current).Select(e => new { C = e.Section.Class.Name, S = e.Section.Name }).FirstOrDefault()
            }).ToListAsync(ct);
        return new ParentDetail(p.Id, p.FullName, p.Mobile, p.AlternateMobile, p.Email, p.Occupation, p.Address, p.UserId != null,
            children.Select(c => new ChildLink(c.StudentId, c.LastName is null ? c.FirstName : $"{c.FirstName} {c.LastName}", c.AdmissionNumber,
                c.E?.C, c.E?.S, c.Relationship, c.IsPrimaryContact, c.CanPayFees, c.Status)).ToList());
    }

    public async Task<ParentDetail> CreateAsync(SaveParentRequest req, CancellationToken ct)
    {
        var mobile = Identifiers.NormalizeMobile(req.Mobile)!;
        await EnsureMobileFreeAsync(mobile, null, ct);
        var p = new Parent();
        Apply(p, req, mobile);
        db.Parents.Add(p);
        await db.SaveChangesAsync(ct);
        return await GetAsync(p.Id, ct);
    }

    public async Task<ParentDetail> UpdateAsync(Guid id, SaveParentRequest req, CancellationToken ct)
    {
        var p = await db.Parents.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Parent");
        var mobile = Identifiers.NormalizeMobile(req.Mobile)!;
        if (mobile != p.Mobile) await EnsureMobileFreeAsync(mobile, id, ct);
        Apply(p, req, mobile);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task<ParentDetail> LinkChildAsync(Guid parentId, LinkChildRequest req, CancellationToken ct)
    {
        if (!await db.Parents.AnyAsync(p => p.Id == parentId, ct)) throw new NotFoundException("Parent");
        await access.EnsureCanAccessStudentAsync(req.StudentId, ct);
        if (!await db.Students.AnyAsync(s => s.Id == req.StudentId, ct)) throw new NotFoundException("Student");
        var existing = await db.ParentStudentMappings.FirstOrDefaultAsync(m => m.ParentId == parentId && m.StudentId == req.StudentId, ct);
        if (req.IsPrimaryContact)
            foreach (var m in await db.ParentStudentMappings.Where(m => m.StudentId == req.StudentId && m.IsPrimaryContact).ToListAsync(ct))
                m.IsPrimaryContact = false;
        if (existing is null)
            db.ParentStudentMappings.Add(new ParentStudentMapping
            {
                ParentId = parentId, StudentId = req.StudentId, Relationship = req.Relationship,
                IsPrimaryContact = req.IsPrimaryContact || !await db.ParentStudentMappings.AnyAsync(m => m.StudentId == req.StudentId, ct),
                CanPayFees = req.CanPayFees
            });
        else
        {
            existing.Relationship = req.Relationship;
            existing.IsPrimaryContact = req.IsPrimaryContact;
            existing.CanPayFees = req.CanPayFees;
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(parentId, ct);
    }

    public async Task<ParentDetail> UnlinkChildAsync(Guid parentId, Guid studentId, CancellationToken ct)
    {
        var m = await db.ParentStudentMappings.FirstOrDefaultAsync(x => x.ParentId == parentId && x.StudentId == studentId, ct)
                ?? throw new NotFoundException("Link");
        db.ParentStudentMappings.Remove(m);
        // Keep a primary contact for the child if others remain.
        if (m.IsPrimaryContact)
        {
            var next = await db.ParentStudentMappings.FirstOrDefaultAsync(x => x.StudentId == studentId && x.ParentId != parentId, ct);
            if (next is not null) next.IsPrimaryContact = true;
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(parentId, ct);
    }

    /// <summary>Creates the parent's app login. Parents activate it themselves with an OTP to their mobile.</summary>
    public async Task<CreateLoginResult> CreateLoginAsync(Guid id, CreateLoginRequest req, CancellationToken ct)
    {
        var p = await db.Parents.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Parent");
        if (p.UserId is not null) throw new ConflictException("This parent already has a login.");
        var userId = await logins.CreateAsync(SystemRole.Parent, p.FullName, p.Email, p.Mobile, req.InitialPassword, null, ct);
        p.UserId = userId;
        await db.SaveChangesAsync(ct);
        return new CreateLoginResult(userId, p.Mobile, string.IsNullOrEmpty(req.InitialPassword));
    }

    // ---------- used by admission & import ----------

    internal async Task<List<ResolvedParent>> ResolveForAdmissionAsync(IReadOnlyList<AdmitParent> input, CancellationToken ct)
    {
        var result = new List<ResolvedParent>();
        foreach (var a in input)
        {
            Parent parent;
            bool created = false;
            if (a.ExistingParentId is { } pid)
                parent = await db.Parents.FirstOrDefaultAsync(p => p.Id == pid, ct) ?? throw new NotFoundException("Parent");
            else
            {
                var mobile = Identifiers.NormalizeMobile(a.Mobile) ?? throw new BusinessRuleException($"Invalid mobile for {a.FullName}.");
                var match = result.FirstOrDefault(r => r.Parent.Mobile == mobile)?.Parent
                            ?? db.Parents.Local.FirstOrDefault(p => p.Mobile == mobile)        // added earlier in the same import batch
                            ?? await db.Parents.FirstOrDefaultAsync(p => p.Mobile == mobile, ct);
                if (match is not null) parent = match;     // sibling: reuse the existing parent
                else
                {
                    parent = new Parent { FullName = a.FullName!.Trim(), Mobile = mobile, Email = Blank(a.Email), Occupation = Blank(a.Occupation) };
                    db.Parents.Add(parent);
                    created = true;
                }
            }
            if (result.Any(r => r.Parent.Id == parent.Id)) continue;
            result.Add(new ResolvedParent(parent, created, a.Relationship, a.IsPrimaryContact, a.CanPayFees));
        }
        if (result.Count > 0 && !result.Any(r => r.IsPrimary)) result[0] = result[0] with { IsPrimary = true };
        return result;
    }

    internal void AddLinks(Guid studentId, IEnumerable<ResolvedParent> parents)
    {
        foreach (var r in parents)
            db.ParentStudentMappings.Add(new ParentStudentMapping
            {
                ParentId = r.Parent.Id, StudentId = studentId, Relationship = r.Relationship, IsPrimaryContact = r.IsPrimary, CanPayFees = r.CanPayFees
            });
    }

    private async Task EnsureMobileFreeAsync(string mobile, Guid? selfId, CancellationToken ct)
    {
        if (await db.Parents.AnyAsync(p => p.Mobile == mobile && p.Id != selfId, ct))
            throw new ConflictException("Another parent already uses this mobile number. Link the child to that parent instead.");
    }

    private static void Apply(Parent p, SaveParentRequest r, string mobile)
    {
        p.FullName = r.FullName.Trim();
        p.Mobile = mobile;
        p.AlternateMobile = Identifiers.NormalizeMobile(r.AlternateMobile);
        p.Email = Blank(r.Email);
        p.Occupation = Blank(r.Occupation);
        p.Address = Blank(r.Address);
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>Creates app logins for students, parents and employees with the right built-in role.</summary>
public sealed class LoginProvisioningService(IAppDbContext db, UserService users, ISessionInvalidator sessions, IClock clock)
{
    public async Task<Guid> CreateAsync(SystemRole? systemRole, string fullName, string? email, string? mobile, string? initialPassword,
        Guid? roleId, CancellationToken ct)
    {
        var role = roleId is not null
            ? await db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, ct)
            : await db.Roles.FirstOrDefaultAsync(r => r.SystemRole == systemRole, ct);
        if (role is null) throw new BusinessRuleException("Role not found.");
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(mobile) && string.IsNullOrEmpty(initialPassword))
            throw new BusinessRuleException("Without an email or mobile number, an initial password is required.");

        // Same person, second role (e.g. a teacher who is also a parent): add the role to their existing login.
        var normMobile = Identifiers.NormalizeMobile(mobile);
        var normEmail = Identifiers.NormalizeEmail(email);
        var existing = await db.Users.FirstOrDefaultAsync(u => (normMobile != null && u.Mobile == normMobile) || (normEmail != null && u.NormalizedEmail == normEmail), ct);
        if (existing is not null)
        {
            await users.AddRoleAsync(existing.Id, role.Id, ct);
            return existing.Id;
        }
        var user = await users.CreateAsync(new CreateUserRequest(fullName, email, mobile, [role.Id], initialPassword, null), ct);
        return user.Id;
    }

    public async Task DeactivateAsync(Guid? userId, CancellationToken ct)
    {
        if (userId is null) return;
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == userId, ct);
        if (u is null || !u.IsActive) return;
        u.IsActive = false;
        u.SecurityStamp = Guid.NewGuid().ToString("N");
        foreach (var t in await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct)) t.RevokedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(userId.Value);
    }
}
