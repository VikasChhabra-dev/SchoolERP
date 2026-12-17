using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Timetabling;

/// <summary>Bell schedule stored in school_settings ("timetable"). Saving keeps attendance's periods-per-day in step.</summary>
public sealed class TimetableSettingsService(IAppDbContext db, AttendanceCalendar calendar, AttendanceSettingsService attendance)
{
    public const string Key = "timetable";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private TimetableSettings? _cached;

    public async Task<TimetableSettings> GetAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        return _cached = row is null ? TimetableSettings.Default : JsonSerializer.Deserialize<TimetableSettings>(row.Value, Json) ?? TimetableSettings.Default;
    }

    public async Task<bool> IsConfiguredAsync(CancellationToken ct) => await db.SchoolSettings.AnyAsync(x => x.Key == Key, ct);

    /// <summary>The plan for every working day: which slots run and the numbered periods.</summary>
    public async Task<IReadOnlyList<DayPlan>> DaysAsync(CancellationToken ct)
    {
        var s = await GetAsync(ct);
        var timings = await calendar.TimingsAsync(ct);
        return Order(timings.WorkingDays).Select(d => Plan(s, d)).ToList();
    }

    public static DayPlan Plan(TimetableSettings s, DayOfWeek d)
    {
        var isShort = s.ShortDays.Contains(d) && s.ShortDaySlots.Count > 0;
        var slots = (isShort ? s.ShortDaySlots : s.Slots).OrderBy(x => x.Start).ToList();
        return new DayPlan(d, isShort, slots, TimetableMath.Periods(slots));
    }

    /// <summary>Monday first, Sunday last (Indian school week).</summary>
    public static IEnumerable<DayOfWeek> Order(IEnumerable<DayOfWeek> days) => days.Distinct().OrderBy(d => ((int)d + 6) % 7);

    public async Task<TimetableSettingsView> ViewAsync(CancellationToken ct)
    {
        var s = await GetAsync(ct);
        var days = await DaysAsync(ct);
        var timings = await calendar.TimingsAsync(ct);
        var inUse = await db.Timetables.AnyAsync(t => !t.IsPublished || t.EffectiveTo == null, ct);
        return new TimetableSettingsView(s, Order(timings.WorkingDays).ToList(), days, TimetableMath.Periods(s.Slots).Count,
            TimetableMath.Periods(s.ShortDaySlots).Count, days.Sum(d => d.Periods.Count), inUse);
    }

    public async Task<TimetableSettingsView> SaveAsync(TimetableSettings input, CancellationToken ct)
    {
        var s = input with
        {
            Slots = input.Slots.Select(x => x with { Label = x.Label.Trim() }).OrderBy(x => x.Start).ToList(),
            ShortDaySlots = input.ShortDays.Count == 0 ? [] : input.ShortDaySlots.Select(x => x with { Label = x.Label.Trim() }).OrderBy(x => x.Start).ToList(),
            ShortDays = input.ShortDays.Distinct().ToList()
        };
        var errors = TimetableMath.Validate(s.Slots, "bell schedule").Concat(s.ShortDays.Count > 0 ? TimetableMath.Validate(s.ShortDaySlots, "short-day bell schedule") : []).ToList();
        if (errors.Count > 0) throw new BusinessRuleException(string.Join(" ", errors));
        var periods = TimetableMath.Periods(s.Slots);
        var shortPeriods = TimetableMath.Periods(s.ShortDaySlots);
        if (shortPeriods.Count > periods.Count) throw new BusinessRuleException("A short day can't have more periods than a normal day.");

        // Periods that timetables in use rely on can't disappear.
        var today = await calendar.TodayAsync(ct);
        var live = db.TimetablePeriods.Where(p => p.SubjectId != null && (!p.Timetable.IsPublished || p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= today));
        var beyond = await live.Where(p => p.PeriodNumber > periods.Count).Select(p => p.Timetable.Section.Class.Name + " " + p.Timetable.Section.Name).Distinct().Take(5).ToListAsync(ct);
        if (beyond.Count > 0)
            throw new BusinessRuleException($"Timetables still use period {periods.Count + 1} or later ({string.Join(", ", beyond)}). Remove those periods from the timetables first.");
        if (s.ShortDays.Count > 0)
        {
            var shortBeyond = await live.Where(p => s.ShortDays.Contains(p.Day) && p.PeriodNumber > shortPeriods.Count)
                .Select(p => p.Timetable.Section.Class.Name + " " + p.Timetable.Section.Name).Distinct().Take(5).ToListAsync(ct);
            if (shortBeyond.Count > 0)
                throw new BusinessRuleException($"On short days only {shortPeriods.Count} periods run, but timetables have later periods on those days ({string.Join(", ", shortBeyond)}).");
        }

        var json = JsonSerializer.Serialize(s, Json);
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json }); else row.Value = json;

        // Snapshot times on the period rows still in use (views always use the schedule itself).
        var rows = await db.TimetablePeriods.Where(p => !p.Timetable.IsPublished || p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= today).ToListAsync(ct);
        foreach (var p in rows)
            if (p.PeriodNumber <= periods.Count) { p.StartTime = periods[p.PeriodNumber - 1].Start; p.EndTime = periods[p.PeriodNumber - 1].End; }

        // Period-wise attendance asks for a period between 1 and PeriodsPerDay: keep it equal to the bell schedule.
        var att = await attendance.GetAsync(ct);
        if (att.PeriodsPerDay != periods.Count) await attendance.SaveAsync(att with { PeriodsPerDay = periods.Count }, ct);
        await db.SaveChangesAsync(ct);
        _cached = s;
        return await ViewAsync(ct);
    }
}

/// <summary>Who may do what with timetables.</summary>
public sealed class TimetableAccess(IAppDbContext db, ICurrentUser caller, StudentAccessService students)
{
    private Guid? _teacherId; private bool _teacherLoaded;

    public bool CanManage => caller.HasPermission(PermissionCatalog.Codes.TimetableManage);
    public bool CanRead => caller.HasPermission(PermissionCatalog.Codes.TimetableRead) || CanManage;
    public Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");

    public async Task<Guid?> TeacherIdAsync(CancellationToken ct)
    {
        if (_teacherLoaded) return _teacherId;
        _teacherLoaded = true;
        if (caller.UserId is not { } uid) return null;
        return _teacherId = await db.Teachers.Where(t => t.UserId == uid && t.IsActive).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
    }

    /// <summary>Office (school-wide student access) and teachers may look at any section's or teacher's timetable.</summary>
    public async Task<bool> IsStaffAsync(CancellationToken ct) => CanManage || (await students.GetScopeAsync(ct)).AllInSchool || await TeacherIdAsync(ct) is not null;

    public void EnsureManage() { if (!CanManage) throw new ForbiddenException(); }

    public void EnsureRead() { if (!CanRead) throw new ForbiddenException(); }

    /// <summary>Students and parents see only the sections their own children are in (current session).</summary>
    public async Task EnsureCanSeeSectionAsync(Guid sectionId, CancellationToken ct)
    {
        EnsureRead();
        if (await IsStaffAsync(ct)) return;
        var scope = await students.GetScopeAsync(ct);
        var ok = await db.StudentEnrollments.AnyAsync(e => e.SectionId == sectionId && e.IsCurrent && scope.StudentIds.Contains(e.StudentId), ct);
        if (!ok) throw new NotFoundException("Section");
    }

    public async Task EnsureCanSeeTeacherAsync(Guid teacherId, CancellationToken ct)
    {
        EnsureRead();
        if (CanManage || (await students.GetScopeAsync(ct)).AllInSchool || await TeacherIdAsync(ct) is not null) return;
        throw new NotFoundException("Teacher");
    }

    public async Task<Guid> SectionOfStudentAsync(Guid studentId, CancellationToken ct)
    {
        await students.EnsureCanAccessStudentAsync(studentId, ct);
        return await db.StudentEnrollments.Where(e => e.StudentId == studentId && e.IsCurrent && e.AcademicSession.IsCurrent).Select(e => (Guid?)e.SectionId).FirstOrDefaultAsync(ct)
               ?? throw new BusinessRuleException("This student isn't in a section this session.");
    }
}

/// <summary>Reads the timetable in force on given dates (published versions only), with names, for views and attendance.</summary>
public sealed class TimetableLookup(IAppDbContext db)
{
    public sealed record VersionRow(Guid Id, Guid SectionId, DateOnly From, DateOnly? To);
    public sealed record PeriodRow(Guid Id, Guid TimetableId, Guid SectionId, DayOfWeek Day, int Period, Guid? SubjectId, Guid? TeacherId, string? Room);

    /// <summary>Published versions overlapping [from, to] for the given sections (all sections when null).</summary>
    public async Task<List<VersionRow>> VersionsAsync(IReadOnlyCollection<Guid>? sectionIds, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var q = db.Timetables.AsNoTracking().Where(t => t.IsPublished && t.EffectiveFrom <= to && (t.EffectiveTo == null || t.EffectiveTo >= from));
        if (sectionIds is not null) q = q.Where(t => sectionIds.Contains(t.SectionId));
        return await q.Select(t => new VersionRow(t.Id, t.SectionId, t.EffectiveFrom, t.EffectiveTo)).ToListAsync(ct);
    }

    public static VersionRow? On(IEnumerable<VersionRow> versions, Guid sectionId, DateOnly d) =>
        versions.Where(v => v.SectionId == sectionId && v.From <= d && (v.To == null || v.To >= d)).MaxBy(v => v.From);

    public async Task<List<PeriodRow>> PeriodsAsync(IReadOnlyCollection<Guid> timetableIds, CancellationToken ct) =>
        await db.TimetablePeriods.AsNoTracking().Where(p => timetableIds.Contains(p.TimetableId) && p.SubjectId != null)
            .Select(p => new PeriodRow(p.Id, p.TimetableId, p.Timetable.SectionId, p.Day, p.PeriodNumber, p.SubjectId, p.TeacherId, p.Room)).ToListAsync(ct);

    public async Task<Dictionary<Guid, string>> SectionNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Sections.IgnoreQueryFilters().AsNoTracking().Where(s => list.Contains(s.Id)).Select(s => new { s.Id, Label = s.Class.Name + " " + s.Name })
            .ToDictionaryAsync(s => s.Id, s => s.Label, ct);
    }

    public async Task<Dictionary<Guid, string>> TeacherNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Teachers.IgnoreQueryFilters().AsNoTracking().Where(t => list.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.FullName, ct);
    }

    public async Task<Dictionary<Guid, (string Code, string Name)>> SubjectsAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Subjects.IgnoreQueryFilters().AsNoTracking().Where(s => list.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => (s.Code, s.Name), ct);
    }

    /// <summary>The cell in force for a section, date and period, and who covers it that day (for period-wise attendance).</summary>
    public async Task<(Guid? SubjectId, Guid? TeacherId, Guid? SubstituteTeacherId)?> CellAsync(Guid sectionId, DateOnly date, int period, CancellationToken ct)
    {
        var v = On(await VersionsAsync([sectionId], date, date, ct), sectionId, date);
        if (v is null) return null;
        var cell = await db.TimetablePeriods.AsNoTracking().Where(p => p.TimetableId == v.Id && p.Day == date.DayOfWeek && p.PeriodNumber == period && p.SubjectId != null)
            .Select(p => new { p.Id, p.SubjectId, p.TeacherId }).FirstOrDefaultAsync(ct);
        if (cell is null) return null;
        var sub = await db.SubstituteAssignments.AsNoTracking().Where(s => s.TimetablePeriodId == cell.Id && s.Date == date).Select(s => (Guid?)s.SubstituteTeacherId).FirstOrDefaultAsync(ct);
        return (cell.SubjectId, cell.TeacherId, sub);
    }
}
