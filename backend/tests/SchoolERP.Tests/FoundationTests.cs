using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests;

public class FoundationTests
{
    private sealed class FakeIdentity : ICurrentTenant, ICurrentUser
    {
        public Guid? SchoolId { get; set; }
        public Guid? BranchId => null;
        public Guid? UserId { get; set; } = Guid.NewGuid();
        public bool IsAuthenticated => true;
        public bool IsSuperAdmin { get; set; }
        public IReadOnlyCollection<string> Roles => [];
        public IReadOnlyCollection<string> Permissions => [];
        public string? IpAddress => "127.0.0.1";
    }

    private sealed class FixedClock : IClock { public DateTime UtcNow { get; } = new(2026, 12, 7, 6, 0, 0, DateTimeKind.Utc); }

    private static (AppDbContext db, FakeIdentity id) NewContext(string dbName, FakeIdentity? id = null)
    {
        id ??= new FakeIdentity();
        var opts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .AddInterceptors(new AuditingInterceptor(id, id, new FixedClock()))
            .Options;
        return (new AppDbContext(opts, id), id);
    }

    private static School NewSchool(string code) => new()
    {
        Code = code, Name = code, Board = Board.CBSE, AddressLine1 = "x", City = "Zirakpur",
        State = "Punjab", PostalCode = "140603", Phone = "0", Email = $"{code}@x.in"
    };

    private static Student NewStudent(string adm) => new()
    {
        AdmissionNumber = adm, FirstName = "Test", AdmissionDate = new(2026, 4, 1),
        DateOfBirth = new(2015, 1, 1), Gender = Gender.Female
    };

    /// <summary>Creates two schools with one student each, written in each school's own context.</summary>
    private static (Guid a, Guid b) SeedTwoSchools(string dbName)
    {
        var (platform, pid) = NewContext(dbName, new FakeIdentity { IsSuperAdmin = true });
        var a = NewSchool("A"); var b = NewSchool("B");
        platform.Schools.AddRange(a, b);
        platform.SaveChanges();

        foreach (var school in new[] { a, b })
        {
            var (db, _) = NewContext(dbName, new FakeIdentity { SchoolId = school.Id });
            db.Students.Add(NewStudent($"{school.Code}-001"));
            db.SaveChanges();
        }
        return (a.Id, b.Id);
    }

    [Fact]
    public void Queries_only_return_rows_of_the_current_school()
    {
        var name = Guid.NewGuid().ToString();
        var (a, b) = SeedTwoSchools(name);

        var (dbA, _) = NewContext(name, new FakeIdentity { SchoolId = a });
        var studentsA = dbA.Students.ToList();
        Assert.Single(studentsA);
        Assert.Equal("A-001", studentsA[0].AdmissionNumber);

        var (dbB, _) = NewContext(name, new FakeIdentity { SchoolId = b });
        Assert.Equal("B-001", Assert.Single(dbB.Students).AdmissionNumber);
    }

    [Fact]
    public void Missing_tenant_fails_closed_and_sees_nothing()
    {
        var name = Guid.NewGuid().ToString();
        SeedTwoSchools(name);
        var (db, _) = NewContext(name, new FakeIdentity { SchoolId = null });
        Assert.Empty(db.Students);
    }

    [Fact]
    public void New_rows_are_stamped_with_school_and_audit_fields()
    {
        var name = Guid.NewGuid().ToString();
        var (a, _) = SeedTwoSchools(name);
        var id = new FakeIdentity { SchoolId = a };
        var (db, _) = NewContext(name, id);

        var s = NewStudent("A-002");
        db.Students.Add(s);
        db.SaveChanges();

        Assert.Equal(a, s.SchoolId);
        Assert.Equal(id.UserId, s.CreatedBy);
        Assert.Equal(DateTimeKind.Utc, s.CreatedAt.Kind);
    }

    [Fact]
    public void Writing_into_another_school_is_blocked()
    {
        var name = Guid.NewGuid().ToString();
        var (a, b) = SeedTwoSchools(name);
        var (db, _) = NewContext(name, new FakeIdentity { SchoolId = a });

        var s = NewStudent("X-1");
        s.SchoolId = b;                       // attacker-controlled body trying to target school B
        db.Students.Add(s);

        Assert.Throws<DomainRuleViolationException>(() => db.SaveChanges());
    }

    [Fact]
    public void Deleting_a_student_is_a_soft_delete()
    {
        var name = Guid.NewGuid().ToString();
        var (a, _) = SeedTwoSchools(name);
        var (db, _) = NewContext(name, new FakeIdentity { SchoolId = a });

        var s = db.Students.Single();
        db.Students.Remove(s);
        db.SaveChanges();

        Assert.Empty(db.Students);                                       // hidden by filter
        var raw = db.Students.IgnoreQueryFilters().Single(x => x.Id == s.Id);
        Assert.True(raw.IsDeleted);
        Assert.NotNull(raw.DeletedAt);
    }

    [Fact]
    public void Financial_records_cannot_be_deleted_or_have_amounts_changed()
    {
        var name = Guid.NewGuid().ToString();
        var (a, _) = SeedTwoSchools(name);
        var (db, _) = NewContext(name, new FakeIdentity { SchoolId = a });
        var student = db.Students.Single();

        var payment = new FeePayment
        {
            StudentId = student.Id, Amount = 5000m, Mode = PaymentMode.Cash,
            Status = PaymentStatus.Success, PaidAt = DateTime.UtcNow, IdempotencyKey = "k1"
        };
        db.FeePayments.Add(payment);
        db.SaveChanges();

        payment.Amount = 4000m;
        Assert.Throws<DomainRuleViolationException>(() => db.SaveChanges());
        db.Entry(payment).Reload();

        db.FeePayments.Remove(payment);
        Assert.Throws<DomainRuleViolationException>(() => db.SaveChanges());
    }
}
