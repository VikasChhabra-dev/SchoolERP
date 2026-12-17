using SchoolERP.Domain.Common;

namespace SchoolERP.Domain.Entities;

public class SchoolClass : SoftDeletableTenantEntity          // table: classes
{
    public Guid? BranchId { get; set; }
    public string Name { get; set; } = null!;                 // "Class 6", "Nursery"
    public int DisplayOrder { get; set; }                     // drives promotion order
    public ICollection<Section> Sections { get; set; } = new List<Section>();
}

public class Section : SoftDeletableTenantEntity
{
    public Guid ClassId { get; set; }
    public SchoolClass Class { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public AcademicSession AcademicSession { get; set; } = null!;
    public string Name { get; set; } = null!;                 // "A"
    public int Capacity { get; set; } = 40;
    public Guid? ClassTeacherId { get; set; }
    public string? RoomNumber { get; set; }
}

public class Subject : SoftDeletableTenantEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public bool HasPractical { get; set; }
    public bool IsElective { get; set; }
}

public class ClassSubject : TenantEntity
{
    public Guid ClassId { get; set; }
    public SchoolClass Class { get; set; } = null!;
    public Guid SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public int PeriodsPerWeek { get; set; }
}

/// <summary>A student's place in a class/section for one session. History is kept across sessions.</summary>
public class StudentEnrollment : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public AcademicSession AcademicSession { get; set; } = null!;
    public Guid SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public int? RollNumber { get; set; }
    public DateOnly EnrolledOn { get; set; }
    public DateOnly? LeftOn { get; set; }
    public bool IsCurrent { get; set; } = true;
}

/// <summary>Which teacher teaches which subject to which section. Drives teacher data access.</summary>
public class TeacherAssignment : TenantEntity
{
    public Guid TeacherId { get; set; }
    public Teacher Teacher { get; set; } = null!;
    public Guid SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public Guid SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
}

/// <summary>
/// One version of a section's weekly timetable. A section has at most one draft (being edited) and a chain of published
/// versions, each in force from EffectiveFrom until the day before the next one starts (EffectiveTo).
/// </summary>
public class Timetable : TenantEntity
{
    public Guid SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public DateOnly EffectiveFrom { get; set; }               // for a draft: the planned start
    public DateOnly? EffectiveTo { get; set; }
    public bool IsPublished { get; set; }
    public DateTime? PublishedAt { get; set; }
    public Guid? PublishedByUserId { get; set; }
    public string? Notes { get; set; }                        // e.g. "Winter timings", "New Hindi teacher"
    public ICollection<TimetablePeriod> Periods { get; set; } = new List<TimetablePeriod>();
}

public class TimetablePeriod : TenantEntity
{
    public Guid TimetableId { get; set; }
    public Timetable Timetable { get; set; } = null!;
    public DayOfWeek Day { get; set; }
    public int PeriodNumber { get; set; }
    public TimeOnly StartTime { get; set; }                   // school-local time
    public TimeOnly EndTime { get; set; }
    public bool IsBreak { get; set; }
    public Guid? SubjectId { get; set; }
    public Guid? TeacherId { get; set; }
    public string? Room { get; set; }
}

/// <summary>Cover for one period on one date. Section, period and subject are copied from the timetable period for lookups.</summary>
public class SubstituteAssignment : TenantEntity
{
    public Guid TimetablePeriodId { get; set; }
    public TimetablePeriod TimetablePeriod { get; set; } = null!;
    public DateOnly Date { get; set; }
    public Guid SectionId { get; set; }
    public int PeriodNumber { get; set; }
    public Guid? SubjectId { get; set; }
    public Guid OriginalTeacherId { get; set; }
    public Guid SubstituteTeacherId { get; set; }
    public string? Reason { get; set; }
}
