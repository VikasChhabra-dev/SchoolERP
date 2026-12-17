using SchoolERP.Domain.Common;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Domain.Entities;

// ---------- Attendance ----------

public class StudentAttendance : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid SectionId { get; set; }
    public Guid AcademicSessionId { get; set; }
    public DateOnly Date { get; set; }                     // school-local date
    /// <summary>0 = the day's attendance. 1..n = a period (period-wise schools); the day row is then derived from the periods.</summary>
    public int PeriodNumber { get; set; }
    public Guid? SubjectId { get; set; }                   // period-wise only
    public AttendanceStatus Status { get; set; }
    public TimeOnly? ArrivalTime { get; set; }
    public string? Remarks { get; set; }
    public Guid MarkedByUserId { get; set; }
}

/// <summary>
/// One per section, date and period: who submitted it and when. Teachers may change a register until the school's
/// cut-off time on the same day; after that only users with attendance.edit, or a teacher whose register was reopened.
/// </summary>
public class AttendanceRegister : TenantEntity
{
    public Guid SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public DateOnly Date { get; set; }
    public int PeriodNumber { get; set; }
    public Guid? SubjectId { get; set; }
    public Guid MarkedByUserId { get; set; }
    public DateTime MarkedAt { get; set; }
    public DateTime? ReopenedUntil { get; set; }
    public Guid? ReopenedBy { get; set; }
}

/// <summary>Every change to an attendance row after first marking (correction audit).</summary>
public class AttendanceLog : TenantEntity
{
    public Guid StudentAttendanceId { get; set; }
    public StudentAttendance StudentAttendance { get; set; } = null!;
    public AttendanceStatus PreviousStatus { get; set; }
    public AttendanceStatus NewStatus { get; set; }
    public string Reason { get; set; } = null!;
    public Guid ChangedBy { get; set; }
    public Guid? AuthorizedBy { get; set; }
}

// ---------- Homework ----------

public class Homework : SoftDeletableTenantEntity
{
    public Guid SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
    public Guid TeacherId { get; set; }
    public Guid AcademicSessionId { get; set; }
    public string Title { get; set; } = null!;
    public string Description { get; set; } = null!;
    public DateTime AssignedAt { get; set; }
    public DateTime DueAt { get; set; }
    public bool RequiresSubmission { get; set; } = true;
    public bool AllowLateSubmission { get; set; } = true;
    public decimal? MaxScore { get; set; }
    public ICollection<Assignment> Assignments { get; set; } = new List<Assignment>();
}

/// <summary>Homework targeted at one section (one homework → many sections).</summary>
public class Assignment : TenantEntity
{
    public Guid HomeworkId { get; set; }
    public Homework Homework { get; set; } = null!;
    public Guid SectionId { get; set; }
    public Section Section { get; set; } = null!;
}

public class AssignmentSubmission : TenantEntity
{
    public Guid AssignmentId { get; set; }
    public Assignment Assignment { get; set; } = null!;
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public DateTime? SubmittedAt { get; set; }
    public string? Content { get; set; }
    public SubmissionStatus Status { get; set; } = SubmissionStatus.Pending;
    public bool IsLate { get; set; }
    public int Attempts { get; set; }                       // times submitted (resubmissions after "return")
    public Guid? SubmittedByUserId { get; set; }            // the student, or a parent for young children
}

public class AssignmentEvaluation : TenantEntity
{
    public Guid SubmissionId { get; set; }
    public AssignmentSubmission Submission { get; set; } = null!;
    public Guid EvaluatedByTeacherId { get; set; }
    public decimal? Score { get; set; }
    public string? Feedback { get; set; }
    public DateTime EvaluatedAt { get; set; }
}

public class LearningMaterial : SoftDeletableTenantEntity
{
    public Guid ClassId { get; set; }
    public Guid SubjectId { get; set; }
    public Guid AcademicSessionId { get; set; }
    public string MaterialType { get; set; } = null!;     // Syllabus | Notes | Worksheet | Material
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public Guid? FileAttachmentId { get; set; }
    public string? LinkUrl { get; set; }                   // e.g. a video lesson
    public Guid UploadedBy { get; set; }
}

// ---------- Examination ----------

public class Examination : SoftDeletableTenantEntity
{
    public Guid AcademicSessionId { get; set; }
    public string Name { get; set; } = null!;              // "Half Yearly 2026"
    public string ExamType { get; set; } = null!;          // Unit Test, Term, Annual, Pre-Board
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public decimal WeightagePercent { get; set; } = 100;
    public Guid? GradeConfigurationId { get; set; }
    public ResultStatus ResultStatus { get; set; } = ResultStatus.Draft;   // Draft until published
    public DateTime? PublishedAt { get; set; }
    public Guid? PublishedBy { get; set; }
    public bool ShowRank { get; set; } = true;                 // some boards discourage ranks; per exam
    public string? PrincipalRemarks { get; set; }              // printed on every report card
    public ICollection<ExaminationSubject> Subjects { get; set; } = new List<ExaminationSubject>();
}

/// <summary>
/// Marks for one exam subject in one section: Draft (teacher editing) → Submitted (locked for the teacher) →
/// Approved (by results.approve). Returned sheets go back to Draft with a reason. Results publish only when every
/// sheet with students is approved.
/// </summary>
public class MarksSheet : TenantEntity
{
    public Guid ExaminationSubjectId { get; set; }
    public ExaminationSubject ExaminationSubject { get; set; } = null!;
    public Guid SectionId { get; set; }
    public Section Section { get; set; } = null!;
    public ResultStatus Status { get; set; } = ResultStatus.Draft;
    public Guid? SubmittedBy { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public Guid? ApprovedBy { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ReturnReason { get; set; }
}

public class ExaminationSubject : TenantEntity
{
    public Guid ExaminationId { get; set; }
    public Examination Examination { get; set; } = null!;
    public Guid ClassId { get; set; }
    public Guid SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
    public DateOnly ExamDate { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public decimal MaxTheoryMarks { get; set; }
    public decimal MaxPracticalMarks { get; set; }
    public decimal PassingMarks { get; set; }
}

public class StudentMark : TenantEntity
{
    public Guid ExaminationSubjectId { get; set; }
    public ExaminationSubject ExaminationSubject { get; set; } = null!;
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public decimal? TheoryMarks { get; set; }
    public decimal? PracticalMarks { get; set; }
    public bool IsAbsent { get; set; }
    public bool IsExempt { get; set; }                     // e.g. medical exemption: left out of totals
    public string? Grade { get; set; }                     // computed by backend grade engine
    public string? Remarks { get; set; }
    public ResultStatus Status { get; set; } = ResultStatus.Draft;
    public Guid EnteredByUserId { get; set; }
}

/// <summary>Board-specific grading scale. Bands stored as JSON: [{min,max,grade,point,remark}].</summary>
public class GradeConfiguration : SoftDeletableTenantEntity
{
    public string Name { get; set; } = null!;              // "CBSE 9-point", "ICSE %"
    public Board Board { get; set; }
    public string BandsJson { get; set; } = "[]";
    public bool IsDefault { get; set; }
}

public class ReportCard : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid ExaminationId { get; set; }
    public Examination Examination { get; set; } = null!;
    public decimal TotalObtained { get; set; }
    public decimal TotalMax { get; set; }
    public decimal Percentage { get; set; }
    public string? OverallGrade { get; set; }
    public int? ClassRank { get; set; }
    public int? SectionRank { get; set; }
    public Guid? SectionId { get; set; }
    public bool Passed { get; set; }
    public int FailedSubjects { get; set; }
    public int? PresentDays { get; set; }                  // attendance in the session up to the exam's end
    public int? WorkingDays { get; set; }
    public string? TeacherRemarks { get; set; }
    public string? PrincipalRemarks { get; set; }
    public Guid? PdfFileId { get; set; }
    public DateTime? GeneratedAt { get; set; }
}

public class BehaviouralRemark : TenantEntity
{
    public Guid StudentId { get; set; }
    public Guid TeacherId { get; set; }
    public DateOnly Date { get; set; }
    public string Category { get; set; } = null!;
    public string Remark { get; set; } = null!;
    public bool VisibleToParent { get; set; } = true;
}
