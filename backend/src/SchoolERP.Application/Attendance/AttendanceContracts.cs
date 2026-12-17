using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Attendance;

public enum AttendanceMode { Daily = 1, PeriodWise = 2 }

/// <summary>Per-school attendance rules (stored as the "attendance" school setting).</summary>
public sealed record AttendanceSettings(
    AttendanceMode Mode,
    int PeriodsPerDay,
    TimeOnly? TeacherCutoffTime,          // after this (school-local), teachers can no longer change today's register
    decimal LowAttendanceThreshold,       // percent, e.g. 75
    bool CountLeaveAsPresent,             // approved leave counts towards the percentage
    bool NotifyParentsOnAbsence,
    bool ParentLeaveRequests,
    int MaxBackdatedLeaveDays,
    bool StaffSelfCheckIn,
    int StaffLateAfterMinutes,            // after office start time
    decimal? CampusLatitude,
    decimal? CampusLongitude,
    int? CampusRadiusMeters)              // self check-in must be within this distance when set
{
    public static AttendanceSettings Default => new(AttendanceMode.Daily, 8, new TimeOnly(11, 0), 75m, false, true, true, 7,
        true, 15, null, null, null);
}

public sealed class AttendanceSettingsValidator : AbstractValidator<AttendanceSettings>
{
    public AttendanceSettingsValidator()
    {
        RuleFor(x => x.Mode).IsInEnum();
        RuleFor(x => x.PeriodsPerDay).InclusiveBetween(1, 12);
        RuleFor(x => x.LowAttendanceThreshold).InclusiveBetween(1, 100);
        RuleFor(x => x.MaxBackdatedLeaveDays).InclusiveBetween(0, 60);
        RuleFor(x => x.StaffLateAfterMinutes).InclusiveBetween(0, 240);
        RuleFor(x => x.CampusLatitude).InclusiveBetween(-90, 90).When(x => x.CampusLatitude is not null);
        RuleFor(x => x.CampusLongitude).InclusiveBetween(-180, 180).When(x => x.CampusLongitude is not null);
        RuleFor(x => x.CampusRadiusMeters).InclusiveBetween(25, 5000).When(x => x.CampusRadiusMeters is not null);
        RuleFor(x => x).Must(x => (x.CampusLatitude is null) == (x.CampusLongitude is null) && (x.CampusLatitude is null) == (x.CampusRadiusMeters is null))
            .WithMessage("Set campus latitude, longitude and radius together, or leave all three empty.");
    }
}

// ---------------- Student registers ----------------

public sealed record SectionAttendanceStatus(
    Guid SectionId, string ClassName, string SectionName, int Strength, bool IsClassTeacher, bool CanMark,
    bool Marked, int PeriodsMarked, int Present, int Absent, int Late, int OnLeave, int HalfDay,
    DateTime? MarkedAt, string? MarkedBy);

public sealed record SectionsForDate(DateOnly Date, bool IsWorkingDay, string? HolidayName, AttendanceMode Mode, int PeriodsPerDay,
    IReadOnlyList<SectionAttendanceStatus> Sections);

public sealed record SubjectOption(Guid SubjectId, string Code, string Name);

public sealed record SheetRow(Guid StudentId, int? RollNumber, string FullName, string AdmissionNumber, Guid? PhotoFileId,
    AttendanceStatus? Status, TimeOnly? ArrivalTime, string? Remarks, bool OnApprovedLeave, AttendanceStatus Suggested);

public sealed record AttendanceSheet(
    Guid SectionId, string ClassName, string SectionName, DateOnly Date, int PeriodNumber, Guid? SubjectId,
    AttendanceMode Mode, int PeriodsPerDay, bool IsWorkingDay, string? HolidayName,
    bool IsMarked, DateTime? MarkedAt, string? MarkedByName,
    bool CanEdit, bool NeedsReason, string? LockedReason, DateTime? ReopenedUntil, bool CanReopen,
    IReadOnlyList<SheetRow> Students, IReadOnlyList<SubjectOption> Subjects);

public sealed record MarkItem(Guid StudentId, AttendanceStatus Status, TimeOnly? ArrivalTime, string? Remarks);

public sealed record SaveRegisterRequest(Guid SectionId, DateOnly Date, int PeriodNumber, Guid? SubjectId, IReadOnlyList<MarkItem> Entries, string? Reason);

public sealed record ReopenRegisterRequest(Guid SectionId, DateOnly Date, int PeriodNumber);

public sealed record CorrectionItem(Guid StudentId, string StudentName, int PeriodNumber, AttendanceStatus PreviousStatus, AttendanceStatus NewStatus,
    string Reason, string ChangedBy, string? AuthorizedBy, DateTime ChangedAt);

public sealed class SaveRegisterValidator : AbstractValidator<SaveRegisterRequest>
{
    public SaveRegisterValidator()
    {
        RuleFor(x => x.SectionId).NotEmpty();
        RuleFor(x => x.PeriodNumber).InclusiveBetween(0, 12);
        RuleFor(x => x.Entries).NotEmpty().Must(e => e.Select(i => i.StudentId).Distinct().Count() == e.Count)
            .WithMessage("Each student can appear only once.");
        RuleForEach(x => x.Entries).ChildRules(e =>
        {
            e.RuleFor(i => i.Status).IsInEnum().NotEqual(AttendanceStatus.Holiday).WithMessage("Holiday is set by the calendar, not marked.");
            e.RuleFor(i => i.Remarks).MaximumLength(200);
        });
        RuleFor(x => x.Reason).MaximumLength(300);
    }
}

// ---------------- Student summaries ----------------

public sealed record AttendanceCounts(int Marked, int Present, int Absent, int Late, int Leave, int HalfDay, decimal? Percentage);

/// <summary>Kind: working | holiday | weekend | future | before-session.</summary>
public sealed record DayMark(DateOnly Date, string Kind, AttendanceStatus? Status, TimeOnly? ArrivalTime, string? Remarks, string? HolidayName);

public sealed record StudentAttendanceSummary(Guid StudentId, string FullName, DateOnly From, DateOnly To, int WorkingDays,
    AttendanceCounts Range, AttendanceCounts Session, decimal Threshold, IReadOnlyList<DayMark> Days);

// ---------------- Student leave ----------------

public sealed record StudentLeaveItem(Guid Id, Guid StudentId, string StudentName, string? ClassName, string? SectionName, int? RollNumber,
    DateOnly FromDate, DateOnly ToDate, int Days, string Reason, LeaveStatus Status, string AppliedByName, DateTime AppliedAt,
    string? ReviewedByName, DateTime? ReviewedAt, string? ReviewComment, bool CanReview, bool CanCancel);

public sealed record ApplyStudentLeaveRequest(Guid StudentId, DateOnly FromDate, DateOnly ToDate, string Reason);
public sealed record ReviewRequest(string? Comment);

public sealed class ApplyStudentLeaveValidator : AbstractValidator<ApplyStudentLeaveRequest>
{
    public ApplyStudentLeaveValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.ToDate).GreaterThanOrEqualTo(x => x.FromDate).WithMessage("'To' must be on or after 'From'.");
        RuleFor(x => x).Must(x => x.ToDate.DayNumber - x.FromDate.DayNumber < 31).WithMessage("A leave request can cover at most 31 days.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed class ReviewValidator : AbstractValidator<ReviewRequest>
{
    public ReviewValidator() => RuleFor(x => x.Comment).MaximumLength(500);
}

// ---------------- Reports ----------------

public sealed record SectionDaily(Guid SectionId, string ClassName, string SectionName, int Strength, bool Marked,
    int Present, int Absent, int Late, int Leave, int HalfDay, decimal? Percentage, string? MarkedBy, DateTime? MarkedAt);

public sealed record DailyReport(DateOnly Date, bool IsWorkingDay, string? HolidayName, IReadOnlyList<SectionDaily> Sections,
    int Strength, int Present, int Absent, int Late, int Leave, int HalfDay, decimal? Percentage, int SectionsNotMarked);

public sealed record RegisterDay(DateOnly Date, string Kind);

public sealed record RegisterRow(Guid StudentId, int? RollNumber, string FullName, string AdmissionNumber, IReadOnlyList<string> Codes, AttendanceCounts Counts);

public sealed record MonthlyRegister(Guid SectionId, string ClassName, string SectionName, int Year, int Month, IReadOnlyList<RegisterDay> Days,
    IReadOnlyList<RegisterRow> Students, int WorkingDays);

public sealed record LowAttendanceRow(Guid StudentId, string FullName, string AdmissionNumber, string ClassName, string SectionName, int? RollNumber,
    AttendanceCounts Counts, string? ParentName, string? ParentMobile);

public sealed record LowAttendanceReport(decimal Threshold, DateOnly From, DateOnly To, IReadOnlyList<LowAttendanceRow> Students);

// ---------------- Staff attendance ----------------

public sealed record StaffAttendanceRow(Guid EmployeeId, EmployeeType EmployeeType, string EmployeeCode, string FullName, string? Designation,
    AttendanceStatus? Status, TimeOnly? CheckIn, TimeOnly? CheckOut, string? Source, string? Remarks, string? LeaveCode, bool HalfDayLeave);

public sealed record StaffDaySheet(DateOnly Date, bool IsWorkingDay, string? HolidayName, bool CanEdit, IReadOnlyList<StaffAttendanceRow> Employees);

public sealed record StaffMarkItem(Guid EmployeeId, EmployeeType EmployeeType, AttendanceStatus Status, TimeOnly? CheckIn, TimeOnly? CheckOut, string? Remarks);

public sealed record SaveStaffAttendanceRequest(DateOnly Date, IReadOnlyList<StaffMarkItem> Entries);

public sealed class SaveStaffAttendanceValidator : AbstractValidator<SaveStaffAttendanceRequest>
{
    public SaveStaffAttendanceValidator()
    {
        RuleFor(x => x.Entries).NotEmpty().Must(e => e.Select(i => (i.EmployeeId, i.EmployeeType)).Distinct().Count() == e.Count)
            .WithMessage("Each employee can appear only once.");
        RuleForEach(x => x.Entries).ChildRules(e =>
        {
            e.RuleFor(i => i.Status).IsInEnum().NotEqual(AttendanceStatus.Holiday);
            e.RuleFor(i => i.EmployeeType).IsInEnum();
            e.RuleFor(i => i.Remarks).MaximumLength(200);
            e.RuleFor(i => i).Must(i => i.CheckIn is null || i.CheckOut is null || i.CheckOut > i.CheckIn).WithMessage("Check-out must be after check-in.");
        });
    }
}

public sealed record StaffMonthRow(Guid EmployeeId, EmployeeType EmployeeType, string EmployeeCode, string FullName, string? Designation,
    IReadOnlyList<string> Codes, int Present, int Absent, int Late, int HalfDay, int Leave, int NotMarked);

public sealed record StaffMonthlyReport(int Year, int Month, IReadOnlyList<RegisterDay> Days, IReadOnlyList<StaffMonthRow> Employees, int WorkingDays);

public sealed record LocationRequest(decimal? Latitude, decimal? Longitude);

public sealed record MyStaffDay(Guid EmployeeId, EmployeeType EmployeeType, string FullName, string EmployeeCode, DateOnly Today,
    bool IsWorkingDay, string? HolidayName, AttendanceStatus? Status, TimeOnly? CheckIn, TimeOnly? CheckOut,
    bool SelfCheckInEnabled, bool NeedsLocation, string? LeaveToday, TimeOnly? OfficeStartTime,
    IReadOnlyList<DayMark> Month, IReadOnlyList<LeaveBalance> Balances);

// ---------------- Staff leave ----------------

public sealed record LeaveTypeItem(Guid Id, string Code, string Name, decimal? AnnualQuota, bool IsPaid, bool AllowHalfDay,
    EmployeeType? AppliesTo, bool IsActive);

public sealed record SaveLeaveTypeRequest(string Code, string Name, decimal? AnnualQuota, bool IsPaid, bool AllowHalfDay, EmployeeType? AppliesTo, bool IsActive);

public sealed class SaveLeaveTypeValidator : AbstractValidator<SaveLeaveTypeRequest>
{
    public SaveLeaveTypeValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(10).Matches("^[A-Za-z0-9]+$").WithMessage("Code may contain only letters and digits.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.AnnualQuota).InclusiveBetween(0, 365).When(x => x.AnnualQuota is not null)
            .Must(q => q is null || q * 2 == decimal.Truncate(q.Value * 2)).WithMessage("Quota must be in steps of half a day.");
        RuleFor(x => x.AppliesTo).IsInEnum().When(x => x.AppliesTo is not null);
    }
}

public sealed record LeaveBalance(Guid LeaveTypeId, string Code, string Name, decimal? Quota, decimal Adjusted, decimal Used, decimal Pending, decimal? Available);

public sealed record StaffLeaveItem(Guid Id, Guid EmployeeId, EmployeeType EmployeeType, string EmployeeCode, string EmployeeName,
    Guid LeaveTypeId, string LeaveCode, string LeaveName, DateOnly FromDate, DateOnly ToDate, bool IsHalfDay, decimal Days, string Reason,
    LeaveStatus Status, DateTime AppliedAt, string? ReviewedByName, DateTime? ReviewedAt, string? ReviewComment, bool CanReview, bool CanCancel);

public sealed record ApplyStaffLeaveRequest(Guid LeaveTypeId, DateOnly FromDate, DateOnly ToDate, bool IsHalfDay, string Reason);

public sealed class ApplyStaffLeaveValidator : AbstractValidator<ApplyStaffLeaveRequest>
{
    public ApplyStaffLeaveValidator()
    {
        RuleFor(x => x.LeaveTypeId).NotEmpty();
        RuleFor(x => x.ToDate).GreaterThanOrEqualTo(x => x.FromDate).WithMessage("'To' must be on or after 'From'.");
        RuleFor(x => x).Must(x => !x.IsHalfDay || x.FromDate == x.ToDate).WithMessage("A half-day leave must be for a single date.");
        RuleFor(x => x).Must(x => x.ToDate.DayNumber - x.FromDate.DayNumber < 62).WithMessage("A leave application can cover at most 62 days.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}

public sealed record EmployeeBalances(Guid EmployeeId, EmployeeType EmployeeType, string EmployeeCode, string FullName, IReadOnlyList<LeaveBalance> Balances);

public sealed record AdjustBalanceRequest(Guid EmployeeId, EmployeeType EmployeeType, Guid LeaveTypeId, decimal Days, string Reason);

public sealed class AdjustBalanceValidator : AbstractValidator<AdjustBalanceRequest>
{
    public AdjustBalanceValidator()
    {
        RuleFor(x => x.EmployeeId).NotEmpty();
        RuleFor(x => x.LeaveTypeId).NotEmpty();
        RuleFor(x => x.EmployeeType).IsInEnum();
        RuleFor(x => x.Days).NotEqual(0).InclusiveBetween(-365, 365).Must(d => d * 2 == decimal.Truncate(d * 2)).WithMessage("Days must be in steps of half a day.");
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
    }
}

public sealed record MyLeave(Guid EmployeeId, EmployeeType EmployeeType, string SessionName, IReadOnlyList<LeaveTypeItem> LeaveTypes,
    IReadOnlyList<LeaveBalance> Balances, IReadOnlyList<StaffLeaveItem> Applications);
