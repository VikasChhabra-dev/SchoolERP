using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Library;

public sealed class LibrarySettingsService(IAppDbContext db)
{
    public const string Key = "library";
    private LibrarySettings? _cached;

    public async Task<LibrarySettings> GetAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        return _cached = row is null ? LibrarySettings.Default : JsonSerializer.Deserialize<LibrarySettings>(row.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? LibrarySettings.Default;
    }

    public async Task<LibrarySettings> SaveAsync(LibrarySettings s, CancellationToken ct)
    {
        var clean = s with { AccessionPrefix = s.AccessionPrefix.Trim().ToUpperInvariant() };
        var json = JsonSerializer.Serialize(clean, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json }); else row.Value = json;
        await db.SaveChangesAsync(ct);
        return _cached = clean;
    }
}

/// <summary>library.manage runs the desk; library.read browses the catalogue; everyone sees their own (and their children's) loans.</summary>
public sealed class LibraryAccess(ICurrentUser caller, StudentAccessService students)
{
    public Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
    public bool CanManage => caller.HasPermission(PermissionCatalog.Codes.LibraryManage);
    public bool CanRead => CanManage || caller.HasPermission(PermissionCatalog.Codes.LibraryRead);
    public void EnsureManage() { if (!CanManage) throw new ForbiddenException(); }
    public void EnsureRead() { if (!CanRead) throw new ForbiddenException(); }
    public async Task<bool> CanSeeStudentAsync(Guid studentId, CancellationToken ct) => CanManage || (await students.GetScopeAsync(ct)).Allows(studentId);
}

/// <summary>Who a loan is for, with display names.</summary>
public sealed class Borrowers(IAppDbContext db)
{
    public sealed record Who(string Name, string? Detail, Guid? UserId, string? Code, string? Photo, bool Active);

    public async Task<Dictionary<Guid, Who>> StudentsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        return await db.Students.AsNoTracking().Where(s => list.Contains(s.Id))
            .Select(s => new
            {
                s.Id, s.FirstName, s.LastName, s.UserId, s.AdmissionNumber, s.PhotoFileId, Active = s.Status == StudentStatus.Active,
                Section = db.StudentEnrollments.Where(e => e.StudentId == s.Id && e.IsCurrent && e.AcademicSessionId == session).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault()
            })
            .ToDictionaryAsync(s => s.Id, s => new Who(string.IsNullOrWhiteSpace(s.LastName) ? s.FirstName : $"{s.FirstName} {s.LastName}", s.Section, s.UserId, s.AdmissionNumber, s.PhotoFileId, s.Active), ct);
    }

    public async Task<Dictionary<Guid, Who>> EmployeesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        var t = await db.Teachers.AsNoTracking().Where(e => list.Contains(e.Id))
            .Select(e => new { e.Id, e.FullName, Detail = e.Designation ?? "Teacher", e.UserId, e.EmployeeCode, e.PhotoFileId, e.IsActive }).ToListAsync(ct);
        var s = await db.Staff.AsNoTracking().Where(e => list.Contains(e.Id))
            .Select(e => new { e.Id, e.FullName, Detail = e.Designation ?? e.Department ?? "Staff", e.UserId, e.EmployeeCode, e.PhotoFileId, e.IsActive }).ToListAsync(ct);
        return t.Concat(s).ToDictionary(e => e.Id, e => new Who(e.FullName, e.Detail, e.UserId, e.EmployeeCode, e.PhotoFileId, e.IsActive));
    }

    /// <summary>The signed-in user's own borrower identities (an employee record and/or a student record).</summary>
    public async Task<(Guid? StudentId, Guid? EmployeeId, EmployeeType? Type)> SelfAsync(Guid userId, CancellationToken ct)
    {
        var student = await db.Students.Where(s => s.UserId == userId).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var teacher = await db.Teachers.Where(e => e.UserId == userId && e.IsActive).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        if (teacher is not null) return (student, teacher, EmployeeType.Teacher);
        var staff = await db.Staff.Where(e => e.UserId == userId && e.IsActive).Select(e => (Guid?)e.Id).FirstOrDefaultAsync(ct);
        return (student, staff, staff is null ? null : EmployeeType.Staff);
    }
}
