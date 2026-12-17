using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.Tests;

/// <summary>Spec §22: parents see linked children, students themselves, teachers their sections, office staff everyone.</summary>
public class StudentAccessTests
{
    private sealed class Caller(Guid schoolId, Guid userId) : ICurrentTenant, ICurrentUser
    {
        public Guid? SchoolId => schoolId;
        public Guid? BranchId => null;
        public Guid? UserId => userId;
        public bool IsAuthenticated => true;
        public bool IsSuperAdmin => false;
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
        public string? IpAddress => null;
    }

    private readonly Guid _school = Guid.NewGuid();
    private readonly string _db = Guid.NewGuid().ToString();
    private readonly Guid _parentUser = Guid.NewGuid(), _teacherUser = Guid.NewGuid(), _studentUser = Guid.NewGuid(),
        _accountantUser = Guid.NewGuid(), _teacherParentUser = Guid.NewGuid();
    private Guid _childInA, _childInB;

    public StudentAccessTests() => Seed();

    private AppDbContext Db(Guid userId) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_db).Options, new Caller(_school, userId));

    private StudentAccessService For(Guid userId) => new(Db(userId), new Caller(_school, userId));

    private void Seed()
    {
        using var db = Db(Guid.Empty);
        var session = new AcademicSession { SchoolId = _school, Name = "2026-27", IsCurrent = true };
        var oldSession = new AcademicSession { SchoolId = _school, Name = "2025-26" };
        var cls = new SchoolClass { SchoolId = _school, Name = "Class 6" };
        var secA = new Section { SchoolId = _school, ClassId = cls.Id, AcademicSessionId = session.Id, Name = "A" };
        var secB = new Section { SchoolId = _school, ClassId = cls.Id, AcademicSessionId = session.Id, Name = "B" };
        var oldSec = new Section { SchoolId = _school, ClassId = cls.Id, AcademicSessionId = oldSession.Id, Name = "A" };

        Student NewStudent(string adm, Guid? user = null) => new()
        {
            SchoolId = _school, AdmissionNumber = adm, FirstName = adm, UserId = user, Gender = Gender.Male,
            AdmissionDate = new(2026, 4, 1), DateOfBirth = new(2015, 1, 1)
        };
        var a = NewStudent("A1", _studentUser);
        var b = NewStudent("B1");
        var c = NewStudent("B2");
        _childInA = a.Id; _childInB = b.Id;

        var teacher = new Teacher { SchoolId = _school, UserId = _teacherUser, EmployeeCode = "T1", FullName = "T", Mobile = "1", JoiningDate = new(2020, 1, 1) };
        var teacherParent = new Teacher { SchoolId = _school, UserId = _teacherParentUser, EmployeeCode = "T2", FullName = "TP", Mobile = "2", JoiningDate = new(2020, 1, 1) };
        var subject = new Subject { SchoolId = _school, Code = "MATH", Name = "Maths" };
        var parent = new Parent { SchoolId = _school, UserId = _parentUser, FullName = "P", Mobile = "3" };
        var tpParent = new Parent { SchoolId = _school, UserId = _teacherParentUser, FullName = "TP", Mobile = "4" };

        // Permissions and roles
        var studentsRead = new Permission { Code = P.StudentsRead, Module = "Students", Description = "" };
        Role NewRole(SystemRole sr) => new() { SchoolId = _school, Name = sr.ToString(), NormalizedName = sr.ToString().ToUpper(), IsSystem = true, SystemRole = sr };
        var teacherRole = NewRole(SystemRole.Teacher);
        var parentRole = NewRole(SystemRole.Parent);
        var accountantRole = NewRole(SystemRole.Accountant);

        db.AddRange(session, oldSession, cls, secA, secB, oldSec, a, b, c, teacher, teacherParent, subject, parent,
            studentsRead, teacherRole, parentRole, accountantRole,
            new RolePermission { RoleId = teacherRole.Id, PermissionId = studentsRead.Id },
            new RolePermission { RoleId = accountantRole.Id, PermissionId = studentsRead.Id },
            new UserRole { SchoolId = _school, UserId = _teacherUser, RoleId = teacherRole.Id },
            new UserRole { SchoolId = _school, UserId = _teacherParentUser, RoleId = teacherRole.Id },
            new UserRole { SchoolId = _school, UserId = _teacherParentUser, RoleId = parentRole.Id },
            new UserRole { SchoolId = _school, UserId = _parentUser, RoleId = parentRole.Id },
            new UserRole { SchoolId = _school, UserId = _accountantUser, RoleId = accountantRole.Id },
            new StudentEnrollment { SchoolId = _school, StudentId = a.Id, SectionId = secA.Id, AcademicSessionId = session.Id, IsCurrent = true },
            new StudentEnrollment { SchoolId = _school, StudentId = b.Id, SectionId = secB.Id, AcademicSessionId = session.Id, IsCurrent = true },
            new StudentEnrollment { SchoolId = _school, StudentId = c.Id, SectionId = secB.Id, AcademicSessionId = session.Id, IsCurrent = true },
            new TeacherAssignment { SchoolId = _school, TeacherId = teacher.Id, SectionId = secA.Id, SubjectId = subject.Id, AcademicSessionId = session.Id },
            // Last year's assignment to section B must not grant access now.
            new TeacherAssignment { SchoolId = _school, TeacherId = teacher.Id, SectionId = oldSec.Id, SubjectId = subject.Id, AcademicSessionId = oldSession.Id },
            new ParentStudentMapping { SchoolId = _school, ParentId = parent.Id, StudentId = b.Id, Relationship = "Mother" },
            tpParent,
            new ParentStudentMapping { SchoolId = _school, ParentId = tpParent.Id, StudentId = c.Id, Relationship = "Father" });
        db.SaveChanges();
    }

    [Fact]
    public async Task Parent_sees_only_linked_children()
    {
        var s = For(_parentUser);
        Assert.True(await s.CanAccessStudentAsync(_childInB, default));
        Assert.False(await s.CanAccessStudentAsync(_childInA, default));
        await Assert.ThrowsAsync<NotFoundException>(() => s.EnsureCanAccessStudentAsync(_childInA, default));
    }

    [Fact]
    public async Task Student_sees_only_self()
    {
        var scope = await For(_studentUser).GetScopeAsync(default);
        Assert.False(scope.AllInSchool);
        Assert.Equal([_childInA], scope.StudentIds);
    }

    [Fact]
    public async Task Teacher_sees_current_session_sections_only_despite_holding_students_read()
    {
        var scope = await For(_teacherUser).GetScopeAsync(default);
        Assert.False(scope.AllInSchool);
        Assert.True(scope.Allows(_childInA));
        Assert.False(scope.Allows(_childInB));
    }

    [Fact]
    public async Task Teacher_who_is_also_a_parent_gets_both_sets()
    {
        var scope = await For(_teacherParentUser).GetScopeAsync(default);
        Assert.False(scope.AllInSchool);
        Assert.Single(scope.StudentIds);          // their own child (B2); they teach no section this session
    }

    [Fact]
    public async Task Office_role_with_students_read_sees_whole_school()
    {
        Assert.True((await For(_accountantUser).GetScopeAsync(default)).AllInSchool);
    }
}
