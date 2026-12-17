using Microsoft.EntityFrameworkCore;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Common;

/// <summary>Which students the caller may see. AllInSchool = no row restriction beyond the tenant filter.</summary>
public sealed record StudentScope(bool AllInSchool, IReadOnlySet<Guid> StudentIds)
{
    public bool Allows(Guid studentId) => AllInSchool || StudentIds.Contains(studentId);
}

/// <summary>
/// Single source of truth for relationship-based access (spec §22):
///  parents → linked children; students → themselves; teachers → students in sections they teach
///  (or are class teacher of) in the current session; office roles with students.read → whole school.
/// Every module that returns student data must go through this.
/// </summary>
public sealed class StudentAccessService(IStudentAccessData db, ICurrentUser caller)
{
    private static readonly SystemRole[] RelationshipRoles = [SystemRole.Teacher, SystemRole.Parent, SystemRole.Student];
    private StudentScope? _cached;

    public async Task<StudentScope> GetScopeAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        if (caller.IsSuperAdmin) return _cached = new StudentScope(true, new HashSet<Guid>());
        var userId = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");

        // School-wide only if a non-relationship role itself grants students.read.
        var officeAccess = await db.UserRoles.AnyAsync(ur => ur.UserId == userId
            && (ur.Role.SystemRole == null || !RelationshipRoles.Contains(ur.Role.SystemRole.Value))
            && ur.Role.RolePermissions.Any(rp => rp.Permission.Code == PermissionCatalog.Codes.StudentsRead), ct);
        if (officeAccess) return _cached = new StudentScope(true, new HashSet<Guid>());

        var ids = new HashSet<Guid>();

        ids.UnionWith(await db.Students.Where(s => s.UserId == userId).Select(s => s.Id).ToListAsync(ct));

        ids.UnionWith(await db.ParentStudentMappings.Where(m => m.Parent.UserId == userId)
            .Select(m => m.StudentId).ToListAsync(ct));

        var teacherIds = await db.Teachers.Where(t => t.UserId == userId && t.IsActive).Select(t => t.Id).ToListAsync(ct);
        if (teacherIds.Count > 0)
        {
            var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
            if (session is not null)
            {
                var sectionIds = await db.TeacherAssignments
                    .Where(a => teacherIds.Contains(a.TeacherId) && a.AcademicSessionId == session)
                    .Select(a => a.SectionId)
                    .Union(db.Sections.Where(s => s.ClassTeacherId != null && teacherIds.Contains(s.ClassTeacherId.Value)
                                                  && s.AcademicSessionId == session).Select(s => s.Id))
                    .ToListAsync(ct);
                ids.UnionWith(await db.StudentEnrollments
                    .Where(e => e.AcademicSessionId == session && sectionIds.Contains(e.SectionId) && e.Student.Status == StudentStatus.Active)
                    .Select(e => e.StudentId).ToListAsync(ct));
            }
        }
        return _cached = new StudentScope(false, ids);
    }

    /// <summary>Employee documents (appointment letters, ID proofs) are for HR/admin only.</summary>
    public bool CanSeeEmployeeDocuments => caller.HasPermission(PermissionCatalog.Codes.EmployeesManage);

    public async Task<bool> CanAccessStudentAsync(Guid studentId, CancellationToken ct) =>
        (await GetScopeAsync(ct)).Allows(studentId);

    public async Task EnsureCanAccessStudentAsync(Guid studentId, CancellationToken ct)
    {
        if (!await CanAccessStudentAsync(studentId, ct)) throw new NotFoundException("Student"); // 404, not 403: don't confirm existence
    }
}

public interface IStudentAccessData
{
    DbSet<UserRole> UserRoles { get; }
    DbSet<Student> Students { get; }
    DbSet<ParentStudentMapping> ParentStudentMappings { get; }
    DbSet<Teacher> Teachers { get; }
    DbSet<TeacherAssignment> TeacherAssignments { get; }
    DbSet<Section> Sections { get; }
    DbSet<StudentEnrollment> StudentEnrollments { get; }
    DbSet<AcademicSession> AcademicSessions { get; }
}
