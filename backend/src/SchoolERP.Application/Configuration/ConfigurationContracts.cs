using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Configuration;

// ---------------- School profile ----------------

public sealed record SchoolProfile(
    Guid Id, string Code, string Name, Board Board, string? AffiliationNumber,
    string AddressLine1, string? AddressLine2, string City, string State, string PostalCode,
    string Phone, string Email, string? Website, string? Gstin, string TimeZone, string CurrencyCode,
    string DefaultLanguage, Guid? LogoFileId);

public sealed record UpdateSchoolProfileRequest(
    string Name, Board Board, string? AffiliationNumber, string AddressLine1, string? AddressLine2,
    string City, string State, string PostalCode, string Phone, string Email, string? Website, string? Gstin,
    string TimeZone, string DefaultLanguage);

public sealed record SchoolOverview(
    string SchoolName, string? CurrentSession, int Branches, int Classes, int SectionsThisSession,
    int Subjects, int ActiveUsers, int HolidaysThisSession, int UpcomingEvents, bool HasGrading, bool HasTimings);

public sealed class UpdateSchoolProfileValidator : AbstractValidator<UpdateSchoolProfileRequest>
{
    public UpdateSchoolProfileValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Board).IsInEnum();
        RuleFor(x => x.AddressLine1).NotEmpty().MaximumLength(300);
        RuleFor(x => x.AddressLine2).MaximumLength(300);
        RuleFor(x => x.City).NotEmpty().MaximumLength(100);
        RuleFor(x => x.State).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PostalCode).NotEmpty().Matches("^[1-9][0-9]{5}$").WithMessage("Enter a 6-digit PIN code.");
        RuleFor(x => x.Phone).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Website).MaximumLength(200);
        RuleFor(x => x.Gstin).Matches("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")
            .When(x => !string.IsNullOrWhiteSpace(x.Gstin)).WithMessage("Enter a valid 15-character GSTIN.");
        RuleFor(x => x.TimeZone).NotEmpty().Must(BeValidTimeZone).WithMessage("Unknown time zone.");
        RuleFor(x => x.DefaultLanguage).Must(l => l is "en" or "hi").WithMessage("Language must be 'en' or 'hi'.");
    }

    private static bool BeValidTimeZone(string tz)
    {
        try { TimeZoneInfo.FindSystemTimeZoneById(tz); return true; }
        catch { return false; }
    }
}

// ---------------- Branches ----------------

public sealed record BranchItem(Guid Id, string Code, string Name, string? Address, string? Phone, bool IsMain, bool IsActive);
public sealed record SaveBranchRequest(string Code, string Name, string? Address, string? Phone, bool IsActive);

public sealed class SaveBranchValidator : AbstractValidator<SaveBranchRequest>
{
    public SaveBranchValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.Phone).MaximumLength(20);
    }
}

// ---------------- Academic sessions ----------------

public sealed record AcademicSessionItem(Guid Id, string Name, DateOnly StartDate, DateOnly EndDate, bool IsCurrent, bool IsLocked,
    int Sections, int Holidays);
public sealed record SaveAcademicSessionRequest(string Name, DateOnly StartDate, DateOnly EndDate);
public sealed record CopyStructureRequest(Guid SourceSessionId, bool CopySections, bool CopyClassSubjects);
public sealed record CopyStructureResult(int SectionsCreated, int ClassSubjectsCreated, int Skipped);

public sealed class SaveAcademicSessionValidator : AbstractValidator<SaveAcademicSessionRequest>
{
    public SaveAcademicSessionValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(20);
        RuleFor(x => x.EndDate).GreaterThan(x => x.StartDate).WithMessage("End date must be after start date.");
        RuleFor(x => x).Must(x => x.EndDate.DayNumber - x.StartDate.DayNumber <= 548)
            .WithMessage("A session cannot be longer than 18 months.");
    }
}

// ---------------- Classes, sections, subjects ----------------

public sealed record ClassItem(Guid Id, string Name, int DisplayOrder, Guid? BranchId, IReadOnlyList<SectionItem> Sections);
public sealed record SaveClassRequest(string Name, int DisplayOrder, Guid? BranchId);

public sealed record SectionItem(Guid Id, Guid ClassId, string ClassName, Guid AcademicSessionId, string Name, int Capacity,
    Guid? ClassTeacherId, string? ClassTeacherName, string? RoomNumber, int StudentCount);
public sealed record SaveSectionRequest(Guid ClassId, Guid AcademicSessionId, string Name, int Capacity, Guid? ClassTeacherId, string? RoomNumber);

public sealed record SubjectItem(Guid Id, string Code, string Name, bool HasPractical, bool IsElective);
public sealed record SaveSubjectRequest(string Code, string Name, bool HasPractical, bool IsElective);

public sealed record ClassSubjectItem(Guid SubjectId, string SubjectCode, string SubjectName, int PeriodsPerWeek);
public sealed record ClassSubjectEntry(Guid SubjectId, int PeriodsPerWeek);
public sealed record SetClassSubjectsRequest(Guid AcademicSessionId, IReadOnlyList<ClassSubjectEntry> Subjects);

public sealed class SaveClassValidator : AbstractValidator<SaveClassRequest>
{
    public SaveClassValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(50);
        RuleFor(x => x.DisplayOrder).InclusiveBetween(0, 100);
    }
}

public sealed class SaveSectionValidator : AbstractValidator<SaveSectionRequest>
{
    public SaveSectionValidator()
    {
        RuleFor(x => x.ClassId).NotEmpty();
        RuleFor(x => x.AcademicSessionId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Capacity).InclusiveBetween(1, 200);
        RuleFor(x => x.RoomNumber).MaximumLength(20);
    }
}

public sealed class SaveSubjectValidator : AbstractValidator<SaveSubjectRequest>
{
    public SaveSubjectValidator()
    {
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20).Matches("^[A-Za-z0-9-]+$");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
    }
}

public sealed class SetClassSubjectsValidator : AbstractValidator<SetClassSubjectsRequest>
{
    public SetClassSubjectsValidator()
    {
        RuleFor(x => x.AcademicSessionId).NotEmpty();
        RuleForEach(x => x.Subjects).ChildRules(s => s.RuleFor(e => e.PeriodsPerWeek).InclusiveBetween(0, 20));
        RuleFor(x => x.Subjects).Must(s => s.Select(e => e.SubjectId).Distinct().Count() == s.Count)
            .WithMessage("A subject can only be listed once.");
    }
}

// ---------------- Timings ----------------

public sealed record SchoolTimings(
    TimeOnly StartTime, TimeOnly EndTime, int LateMarkAfterMinutes,
    IReadOnlyList<DayOfWeek> WorkingDays, TimeOnly? HalfDayEndTime, IReadOnlyList<DayOfWeek> HalfDays,
    TimeOnly? OfficeStartTime, TimeOnly? OfficeEndTime)
{
    public static SchoolTimings Default => new(new(8, 0), new(14, 0), 15,
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday],
        new(12, 0), [], new(7, 30), new(15, 0));
}

public sealed class SchoolTimingsValidator : AbstractValidator<SchoolTimings>
{
    public SchoolTimingsValidator()
    {
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime).WithMessage("School must end after it starts.");
        RuleFor(x => x.LateMarkAfterMinutes).InclusiveBetween(0, 120);
        RuleFor(x => x.WorkingDays).NotEmpty().WithMessage("Select at least one working day.");
        RuleFor(x => x).Must(x => x.HalfDays.All(d => x.WorkingDays.Contains(d)))
            .WithMessage("Half days must also be working days.");
        RuleFor(x => x).Must(x => x.HalfDays.Count == 0 || (x.HalfDayEndTime is { } h && h > x.StartTime && h < x.EndTime))
            .WithMessage("Half-day end time must fall between start and end time.");
        RuleFor(x => x).Must(x => x.OfficeStartTime is null || x.OfficeEndTime is null || x.OfficeEndTime > x.OfficeStartTime)
            .WithMessage("Office must close after it opens.");
    }
}

// ---------------- Holidays, events, calendar ----------------

public sealed record HolidayItem(Guid Id, Guid AcademicSessionId, string Name, DateOnly FromDate, DateOnly ToDate, int Days);
public sealed record SaveHolidayRequest(Guid AcademicSessionId, string Name, DateOnly FromDate, DateOnly ToDate);

public sealed record EventItem(Guid Id, string Title, string? Description, DateTime StartsAt, DateTime EndsAt, string? Location, AudienceType Audience);
/// <summary>Times are UTC (ISO 8601 with Z). Clients convert from the school's time zone.</summary>
public sealed record SaveEventRequest(string Title, string? Description, DateTime StartsAt, DateTime EndsAt, string? Location, AudienceType Audience);

public sealed record CalendarEntry(string Kind, Guid Id, string Title, DateOnly From, DateOnly To, string? Detail);
public sealed record CalendarView(DateOnly From, DateOnly To, IReadOnlyList<CalendarEntry> Entries, int WorkingDays);

public sealed class SaveHolidayValidator : AbstractValidator<SaveHolidayRequest>
{
    public SaveHolidayValidator()
    {
        RuleFor(x => x.AcademicSessionId).NotEmpty();
        RuleFor(x => x.Name).NotEmpty().MaximumLength(150);
        RuleFor(x => x.ToDate).GreaterThanOrEqualTo(x => x.FromDate).WithMessage("End date cannot be before start date.");
        RuleFor(x => x).Must(x => x.ToDate.DayNumber - x.FromDate.DayNumber <= 60).WithMessage("A holiday cannot exceed 60 days.");
    }
}

public sealed class SaveEventValidator : AbstractValidator<SaveEventRequest>
{
    public SaveEventValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Description).MaximumLength(500);
        RuleFor(x => x.Location).MaximumLength(150);
        RuleFor(x => x.EndsAt).GreaterThan(x => x.StartsAt).WithMessage("Event must end after it starts.");
        RuleFor(x => x.Audience).IsInEnum();
    }
}

// ---------------- Grading ----------------

/// <summary>A grade applies from MinPercent (inclusive) up to the next higher band's MinPercent.</summary>
public sealed record GradeBand(decimal MinPercent, string Grade, decimal? GradePoint, string? Remark, bool IsFail = false);

public sealed record GradeConfigItem(Guid Id, string Name, Board Board, bool IsDefault, IReadOnlyList<GradeBand> Bands);
public sealed record SaveGradeConfigRequest(string Name, Board Board, bool IsDefault, IReadOnlyList<GradeBand> Bands);
public sealed record GradePreset(string Key, string Name, Board Board, IReadOnlyList<GradeBand> Bands);
public sealed record GradeResult(string Grade, decimal? GradePoint, string? Remark, bool IsFail);

public sealed class SaveGradeConfigValidator : AbstractValidator<SaveGradeConfigRequest>
{
    public SaveGradeConfigValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Board).IsInEnum();
        RuleFor(x => x.Bands).NotEmpty().Must(b => b.Count <= 20).WithMessage("At most 20 grade bands.");
        RuleForEach(x => x.Bands).ChildRules(b =>
        {
            b.RuleFor(g => g.MinPercent).InclusiveBetween(0, 100);
            b.RuleFor(g => g.Grade).NotEmpty().MaximumLength(10);
            b.RuleFor(g => g.GradePoint).InclusiveBetween(0, 10).When(g => g.GradePoint is not null);
            b.RuleFor(g => g.Remark).MaximumLength(100);
        });
        RuleFor(x => x.Bands).Must(b => b.Any(g => g.MinPercent == 0)).WithMessage("One band must start at 0% so every score gets a grade.")
            .Must(b => b.Select(g => g.MinPercent).Distinct().Count() == b.Count).WithMessage("Two bands cannot start at the same percentage.")
            .Must(b => b.Select(g => g.Grade.Trim().ToUpperInvariant()).Distinct().Count() == b.Count).WithMessage("Grade names must be unique.");
    }
}
