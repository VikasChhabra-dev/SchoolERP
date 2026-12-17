using SchoolERP.Domain.Common;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Domain.Entities;

public class Student : SoftDeletableTenantEntity
{
    public Guid? UserId { get; set; }
    public Guid? BranchId { get; set; }
    public string AdmissionNumber { get; set; } = null!;     // unique per school
    public DateOnly AdmissionDate { get; set; }
    public string FirstName { get; set; } = null!;
    public string? LastName { get; set; }
    public DateOnly DateOfBirth { get; set; }
    public Gender Gender { get; set; }
    public string? BloodGroup { get; set; }
    public string? PhotoFileId { get; set; }
    public string? Address { get; set; }
    public string? PreviousSchool { get; set; }
    public StudentStatus Status { get; set; } = StudentStatus.Active;
    public DateOnly? WithdrawnOn { get; set; }
    public string? WithdrawalReason { get; set; }
    public string? TransferCertificateNumber { get; set; }
    public string? TransferredToSchool { get; set; }
    /// <summary>UDISE+ Permanent Education Number (optional, used in government returns).</summary>
    public string? PenNumber { get; set; }

    public ICollection<StudentEnrollment> Enrollments { get; set; } = new List<StudentEnrollment>();
    public ICollection<ParentStudentMapping> Parents { get; set; } = new List<ParentStudentMapping>();
}

public class Parent : SoftDeletableTenantEntity
{
    public Guid? UserId { get; set; }
    public string FullName { get; set; } = null!;
    public string Mobile { get; set; } = null!;
    public string? AlternateMobile { get; set; }
    public string? Email { get; set; }
    public string? Occupation { get; set; }
    public string? Address { get; set; }
    public ICollection<ParentStudentMapping> Children { get; set; } = new List<ParentStudentMapping>();
}

/// <summary>Authorisation source for "parents only see their linked children".</summary>
public class ParentStudentMapping : TenantEntity
{
    public Guid ParentId { get; set; }
    public Parent Parent { get; set; } = null!;
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public string Relationship { get; set; } = null!;        // Father / Mother / Guardian
    public bool IsPrimaryContact { get; set; }
    public bool CanPayFees { get; set; } = true;
}

/// <summary>Documents of a teacher or staff member (appointment letter, qualifications, ID proof…).</summary>
public class EmployeeDocument : SoftDeletableTenantEntity
{
    public Guid EmployeeId { get; set; }
    public EmployeeType EmployeeType { get; set; }
    public string DocumentType { get; set; } = null!;
    public Guid FileAttachmentId { get; set; }
}

/// <summary>Gap-free, concurrency-safe counters per school (admission numbers, employee codes, TC numbers).</summary>
public class NumberSequence : TenantEntity
{
    public string Key { get; set; } = null!;
    public long NextValue { get; set; } = 1;
    public uint RowVersion { get; set; }
}

public class StudentDocument : SoftDeletableTenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public string DocumentType { get; set; } = null!;        // Birth certificate, TC, Aadhaar (masked)...
    public Guid FileAttachmentId { get; set; }
    public bool IsVerified { get; set; }
}

/// <summary>Shared employee record; Teacher and Staff are separate tables per spec.</summary>
public abstract class Employee : SoftDeletableTenantEntity
{
    public Guid? UserId { get; set; }
    public Guid? BranchId { get; set; }
    public string EmployeeCode { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public Gender Gender { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string Mobile { get; set; } = null!;
    public string? Email { get; set; }
    public DateOnly JoiningDate { get; set; }
    public DateOnly? RelievingDate { get; set; }
    public string? Designation { get; set; }
    public string? Qualification { get; set; }
    public string? PhotoFileId { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Teacher : Employee { public string? Specialization { get; set; } }
public class Staff : Employee { public string? Department { get; set; } }

public class EmployeeAttendance : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public EmployeeType EmployeeType { get; set; }
    public DateOnly Date { get; set; }
    public AttendanceStatus Status { get; set; }
    public TimeOnly? CheckIn { get; set; }
    public TimeOnly? CheckOut { get; set; }
    public string? Source { get; set; }                      // manual | app | leave | biometric
    public string? Remarks { get; set; }
    public Guid? MarkedByUserId { get; set; }
}

/// <summary>A school-defined kind of staff leave (CL, SL, EL, LWP...). AnnualQuota null = no limit (e.g. leave without pay).</summary>
public class LeaveType : SoftDeletableTenantEntity
{
    public string Code { get; set; } = null!;
    public string Name { get; set; } = null!;
    public decimal? AnnualQuota { get; set; }
    public bool IsPaid { get; set; } = true;
    public bool AllowHalfDay { get; set; } = true;
    public EmployeeType? AppliesTo { get; set; }              // null = teachers and staff
    public bool IsActive { get; set; } = true;
}

public class EmployeeLeave : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public EmployeeType EmployeeType { get; set; }
    public Guid LeaveTypeId { get; set; }
    public LeaveType LeaveType { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public bool IsHalfDay { get; set; }
    public decimal Days { get; set; }                        // working days, computed by the server
    public string Reason { get; set; } = null!;
    public LeaveStatus Status { get; set; } = LeaveStatus.Pending;
    public Guid AppliedByUserId { get; set; }
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewComment { get; set; }
}

/// <summary>Manual credit or debit to a leave balance for one session (carry-forward, joining mid-year, correction).</summary>
public class LeaveBalanceAdjustment : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public EmployeeType EmployeeType { get; set; }
    public Guid LeaveTypeId { get; set; }
    public Guid AcademicSessionId { get; set; }
    public decimal Days { get; set; }
    public string Reason { get; set; } = null!;
}

public class EmployeeSalary : TenantEntity, IImmutableFinancialRecord
{
    public Guid EmployeeId { get; set; }
    public EmployeeType EmployeeType { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public decimal Basic { get; set; }
    public decimal Allowances { get; set; }
    public decimal Deductions { get; set; }
    public decimal NetPay { get; set; }
    public string CurrencyCode { get; set; } = "INR";
    public DateOnly? PaidOn { get; set; }
    public string? PaymentReference { get; set; }
    public Guid? PayrollRunId { get; set; }
    public int DaysInMonth { get; set; }
    public decimal PayableDays { get; set; }
    public decimal LopDays { get; set; }                      // loss of pay: unpaid leave + absences
    public decimal LopAmount { get; set; }
    public decimal GrossEarnings { get; set; }
    public string BreakdownJson { get; set; } = "[]";         // payslip lines
    public Guid? ReversalOfSalaryId { get; set; }
    public bool IsReversed { get; set; }
    public string? EmployeeName { get; set; }                 // frozen for the payslip
    public string? EmployeeCode { get; set; }
    public string? Designation { get; set; }
}

/// <summary>An employee's pay from a date: basic plus earnings and deductions (fixed or % of basic). History is kept by EffectiveFrom.</summary>
public class EmployeeSalaryStructure : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public EmployeeType EmployeeType { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public decimal Basic { get; set; }
    public string ComponentsJson { get; set; } = "[]";
    public string? Remarks { get; set; }
}

/// <summary>A month's payroll once finalized; salaries become immutable rows.</summary>
public class PayrollRun : TenantEntity
{
    public int Year { get; set; }
    public int Month { get; set; }
    public PayrollStatus Status { get; set; } = PayrollStatus.Finalized;
    public Guid FinalizedBy { get; set; }
    public DateTime FinalizedAt { get; set; }
    public string? Notes { get; set; }
}

/// <summary>One-off bonus (positive) or deduction (negative) for an employee in a month, editable until that month is finalized.</summary>
public class PayrollAdjustment : TenantEntity
{
    public Guid EmployeeId { get; set; }
    public EmployeeType EmployeeType { get; set; }
    public int Year { get; set; }
    public int Month { get; set; }
    public string Label { get; set; } = null!;
    public decimal Amount { get; set; }
}
