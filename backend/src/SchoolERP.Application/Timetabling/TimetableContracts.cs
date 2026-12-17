using FluentValidation;

namespace SchoolERP.Application.Timetabling;

// ---------------- Bell schedule ----------------

/// <summary>
/// The school's bell schedule. Short days (for example Saturday) use their own, shorter list; a timetable's cells for
/// periods beyond the short day's count simply don't run on that day.
/// </summary>
public sealed record TimetableSettings(IReadOnlyList<BellSlot> Slots, IReadOnlyList<DayOfWeek> ShortDays, IReadOnlyList<BellSlot> ShortDaySlots,
    int MaxTeacherPeriodsPerDay, int MaxSameSubjectPerDay)
{
    public static TimetableSettings Default => new(
    [
        new("Period 1", new(8, 0), new(8, 40), false), new("Period 2", new(8, 40), new(9, 20), false), new("Period 3", new(9, 20), new(10, 0), false),
        new("Recess", new(10, 0), new(10, 15), true),
        new("Period 4", new(10, 15), new(10, 55), false), new("Period 5", new(10, 55), new(11, 35), false), new("Period 6", new(11, 35), new(12, 15), false),
        new("Lunch", new(12, 15), new(12, 40), true),
        new("Period 7", new(12, 40), new(13, 20), false), new("Period 8", new(13, 20), new(14, 0), false),
    ], [], [], 7, 2);
}

public sealed class TimetableSettingsValidator : AbstractValidator<TimetableSettings>
{
    public TimetableSettingsValidator()
    {
        RuleFor(x => x.Slots).NotEmpty();
        RuleFor(x => x.Slots.Count).LessThanOrEqualTo(20).WithMessage("At most 20 rows in a bell schedule.");
        RuleFor(x => x.ShortDaySlots.Count).LessThanOrEqualTo(20).WithMessage("At most 20 rows in a bell schedule.");
        RuleForEach(x => x.Slots).Must(s => s.Label.Length <= 30).WithMessage("Names are at most 30 characters.");
        RuleForEach(x => x.ShortDaySlots).Must(s => s.Label.Length <= 30).WithMessage("Names are at most 30 characters.");
        RuleFor(x => x).Must(x => x.ShortDays.Count == 0 || x.ShortDaySlots.Count > 0).WithMessage("Add the bell schedule for short days, or choose no short days.");
        RuleFor(x => x.MaxTeacherPeriodsPerDay).InclusiveBetween(1, 12);
        RuleFor(x => x.MaxSameSubjectPerDay).InclusiveBetween(1, 4);
    }
}

public sealed record DayPlan(DayOfWeek Day, bool IsShort, IReadOnlyList<BellSlot> Slots, IReadOnlyList<PeriodTime> Periods);

public sealed record TimetableSettingsView(TimetableSettings Settings, IReadOnlyList<DayOfWeek> WorkingDays, IReadOnlyList<DayPlan> Days,
    int PeriodsPerDay, int ShortDayPeriods, int TeachingPeriodsPerWeek, bool InUse);

// ---------------- Overview & editor ----------------

public sealed record SectionTimetableStatus(Guid SectionId, Guid ClassId, string ClassName, string SectionName, string? ClassTeacher,
    Guid? CurrentId, DateOnly? CurrentFrom, Guid? UpcomingId, DateOnly? UpcomingFrom, Guid? DraftId, DateOnly? DraftFrom,
    int Required, int Planned, int SubjectsWithoutTeacher);

public sealed record TimetableOverview(Guid? SessionId, string? SessionName, bool SessionLocked, int TeachingPeriodsPerWeek,
    int Sections, int WithTimetable, int Drafts, IReadOnlyList<SectionTimetableStatus> Items, bool CanManage);

public sealed record TeacherOption(Guid TeacherId, string Name);

public sealed record TimetableSubject(Guid SubjectId, string Code, string Name, int PeriodsPerWeek, int Planned, IReadOnlyList<TeacherOption> Teachers);

public sealed record CellView(DayOfWeek Day, int Period, Guid? SubjectId, string? SubjectCode, string? SubjectName, Guid? TeacherId, string? TeacherName,
    string? Room, IReadOnlyList<string> Warnings);

public sealed record ClashView(string Kind, DayOfWeek Day, int Period, string Message, Guid OtherSectionId, string OtherSection);

public sealed record TimetableVersion(Guid Id, bool IsPublished, DateOnly EffectiveFrom, DateOnly? EffectiveTo, DateTime? PublishedAt, string? PublishedBy,
    string? Notes, int Periods, string State);   // State: draft | current | upcoming | past

public sealed record TimetableEditor(Guid SectionId, Guid ClassId, string ClassName, string SectionName, string? SectionRoom, Guid SessionId, string SessionName,
    bool SessionLocked, DateOnly Today, IReadOnlyList<DayPlan> Days, TimetableVersion? Version, IReadOnlyList<CellView> Cells,
    IReadOnlyList<TimetableSubject> Subjects, IReadOnlyList<ClashView> Clashes, IReadOnlyList<TimetableVersion> History, bool CanManage);

public sealed record CellInput(DayOfWeek Day, int Period, Guid? SubjectId, Guid? TeacherId, string? Room);

public sealed record SaveDraftRequest(DateOnly EffectiveFrom, string? Notes, IReadOnlyList<CellInput> Cells);

public sealed class SaveDraftValidator : AbstractValidator<SaveDraftRequest>
{
    public SaveDraftValidator()
    {
        RuleFor(x => x.Cells.Count).LessThanOrEqualTo(7 * 12);
        RuleFor(x => x.Notes).MaximumLength(200);
        RuleForEach(x => x.Cells).ChildRules(c =>
        {
            c.RuleFor(x => x.Period).InclusiveBetween(1, 12);
            c.RuleFor(x => x.Room).MaximumLength(40);
            c.RuleFor(x => x).Must(x => x.SubjectId is not null || x.TeacherId is null).WithMessage("Choose a subject for every period that has a teacher.");
        });
    }
}

/// <summary>Source: "empty", "current" (copy the timetable in force), "section" (copy another section's), "generate".</summary>
public sealed record NewDraftRequest(string Source, Guid? FromSectionId, DateOnly? EffectiveFrom);

public sealed class NewDraftValidator : AbstractValidator<NewDraftRequest>
{
    public NewDraftValidator()
    {
        RuleFor(x => x.Source).Must(s => s is "empty" or "current" or "section" or "generate").WithMessage("Choose how to start the draft.");
        RuleFor(x => x.FromSectionId).NotNull().When(x => x.Source == "section").WithMessage("Choose the section to copy.");
    }
}

public sealed record PublishRequest(DateOnly EffectiveFrom);

public sealed record PublishResult(TimetableEditor Editor, int SubstitutionsRemoved);

public sealed record GenerateRequest(IReadOnlyList<Guid>? SectionIds, bool KeepExistingCells, DateOnly? EffectiveFrom);

public sealed record UnplacedView(Guid SectionId, string Section, string Subject, int Missing, string Reason);

public sealed record GenerateResult(int Sections, int PeriodsPlaced, IReadOnlyList<UnplacedView> Unplaced, IReadOnlyList<string> SkippedSections);

// ---------------- Views ----------------

public sealed record SubstituteInfo(Guid Id, Guid TeacherId, string TeacherName, Guid OriginalTeacherId, string OriginalTeacherName, string? Reason);

/// <summary>One period as somebody will live it on a date. In a teacher's view, Section is the class taught and IsCover marks a substitution.</summary>
public sealed record WeekCell(int Period, string Label, TimeOnly Start, TimeOnly End, Guid? TimetablePeriodId, Guid? SubjectId, string? SubjectCode, string? Subject,
    Guid? TeacherId, string? Teacher, string? Room, Guid? SectionId, string? Section, SubstituteInfo? Substitute, bool IsCover, bool IsCoveredByOther);

/// <summary>Kind: working | holiday | weekend | outside-session | no-timetable.</summary>
public sealed record WeekDay(DateOnly Date, DayOfWeek Day, string Kind, string? Holiday, bool IsShort, IReadOnlyList<BellSlot> Slots, IReadOnlyList<WeekCell> Periods);

public sealed record WeekView(string Kind, Guid Id, string Title, string? Subtitle, DateOnly WeekStart, DateOnly Today, IReadOnlyList<WeekDay> Days,
    int TeachingPeriods, bool HasTimetable);

public sealed record TodayView(DateOnly Date, string Kind, string? Holiday, string Title, IReadOnlyList<WeekCell> Periods, int? CurrentPeriod, int? NextPeriod, TimeOnly Now);

// ---------------- Substitutions ----------------

public sealed record CoverNeed(Guid TimetablePeriodId, int Period, TimeOnly Start, TimeOnly End, Guid SectionId, string Section, Guid? SubjectId, string? Subject,
    Guid TeacherId, string Teacher, SubstituteInfo? Cover);

public sealed record AbsentTeacher(Guid TeacherId, string Name, string Why, bool HalfDay, IReadOnlyList<CoverNeed> Periods);

public sealed record SubstitutionDay(DateOnly Date, string Kind, string? Holiday, bool IsPast, IReadOnlyList<AbsentTeacher> Absent, IReadOnlyList<CoverNeed> OtherCovers,
    int Needed, int Covered, bool CanManage);

public sealed record FreeTeacher(Guid TeacherId, string Name, string? Specialization, int PeriodsToday, int CoversThisWeek, bool TeachesSection, bool TeachesSubject);

public sealed record AssignSubstituteRequest(Guid TimetablePeriodId, DateOnly Date, Guid SubstituteTeacherId, string? Reason);

public sealed class AssignSubstituteValidator : AbstractValidator<AssignSubstituteRequest>
{
    public AssignSubstituteValidator() => RuleFor(x => x.Reason).MaximumLength(200);
}

// ---------------- Reports ----------------

public sealed record TeacherLoad(Guid TeacherId, string Name, string? Specialization, int PeriodsPerWeek, int MaxPerDay, IReadOnlyList<int> ByDay,
    int Sections, int Subjects, int FreePerWeek, int CoversThisMonth, int CoveredForThisMonth);

public sealed record TeacherLoadReport(DateOnly Date, IReadOnlyList<DayOfWeek> Days, int TeachingPeriodsPerWeek, IReadOnlyList<TeacherLoad> Teachers);

public sealed record CoverageRow(Guid SectionId, string Section, Guid SubjectId, string Subject, int Required, int Planned, string? Teachers);

public sealed record CoverageReport(DateOnly Date, int Sections, int SectionsWithTimetable, int ShortRows, IReadOnlyList<CoverageRow> Rows);
