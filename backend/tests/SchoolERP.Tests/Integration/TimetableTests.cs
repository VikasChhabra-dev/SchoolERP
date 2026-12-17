using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Timetabling;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 11 against the demo school: every section has a generated timetable published from 1 April, Saturday is a
/// short day of five periods, and Class 9 A has a revised timetable from 16 November.
/// </summary>
public class TimetableTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(J))!;
    }

    private static async Task<(HttpStatusCode Code, string Body)> Fail(Task<HttpResponseMessage> call)
    {
        var res = await call;
        return (res.StatusCode, await res.Content.ReadAsStringAsync());
    }

    private async Task<T> InSchoolAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var school = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Schools.IgnoreQueryFilters().Where(s => s.Code == Demo).Select(s => s.Id).FirstAsync();
        using var s2 = api.Services.CreateScope();
        s2.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem(school);
        return await work(s2.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static DateOnly TodayIst => DateOnly.FromDateTime(DateTime.UtcNow + TimeSpan.FromHours(5.5));

    /// <summary>The first working day from today on (Monday–Saturday, not a holiday).</summary>
    private async Task<DateOnly> NextWorkingDayAsync(DateOnly from)
    {
        var holidays = await InSchoolAsync(db => db.Holidays.Select(h => new { h.FromDate, h.ToDate }).ToListAsync());
        var d = from;
        while (d.DayOfWeek == DayOfWeek.Sunday || holidays.Any(h => h.FromDate <= d && h.ToDate >= d)) d = d.AddDays(1);
        return d;
    }

    private async Task<SectionTimetableStatus> SectionAsync(HttpClient c, string cls, string sec) =>
        (await Ok<TimetableOverview>(c.GetAsync("/api/v1/timetable/overview"))).Items.Single(i => i.ClassName == cls && i.SectionName == sec);

    // ---------------- bell schedule ----------------

    [Fact]
    public async Task Bell_schedule_is_validated_and_protects_periods_in_use()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var view = await Ok<TimetableSettingsView>(admin.GetAsync("/api/v1/timetable/settings"));
        Assert.Equal((8, 5, 45), (view.PeriodsPerDay, view.ShortDayPeriods, view.TeachingPeriodsPerWeek));
        Assert.True(view.InUse);
        Assert.True(view.Days.Single(d => d.Day == DayOfWeek.Saturday).IsShort);

        var overlap = view.Settings with { Slots = view.Settings.Slots.Select((s, i) => i == 1 ? s with { Start = s.Start.AddMinutes(-10) } : s).ToList() };
        var (code, body) = await Fail(admin.PutAsJsonAsync("/api/v1/timetable/settings", overlap, J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("overlap", body);

        // Dropping period 8 while timetables use it is refused.
        var shorter = view.Settings with { Slots = view.Settings.Slots.Where(s => s.Label != "Period 8").ToList() };
        (code, body) = await Fail(admin.PutAsJsonAsync("/api/v1/timetable/settings", shorter, J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("period 8", body);

        // Moving lunch by five minutes is fine and re-times the periods.
        var later = view.Settings with { Slots = view.Settings.Slots.Select(s => s.Label switch
        {
            "Lunch" => s with { End = s.End.AddMinutes(5) }, "Period 7" => s with { Start = s.Start.AddMinutes(5), End = s.End.AddMinutes(5) },
            "Period 8" => s with { Start = s.Start.AddMinutes(5), End = s.End.AddMinutes(5) }, _ => s
        }).ToList() };
        var saved = await Ok<TimetableSettingsView>(admin.PutAsJsonAsync("/api/v1/timetable/settings", later, J));
        Assert.Equal(new TimeOnly(14, 5), saved.Days.First(d => !d.IsShort).Periods[^1].End);
        await Ok<TimetableSettingsView>(admin.PutAsJsonAsync("/api/v1/timetable/settings", view.Settings, J));

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.PutAsJsonAsync("/api/v1/timetable/settings", view.Settings, J))).Code);
    }

    // ---------------- generated demo timetables ----------------

    [Fact]
    public async Task Demo_timetables_cover_every_subject_without_clashes()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var overview = await Ok<TimetableOverview>(admin.GetAsync("/api/v1/timetable/overview"));
        Assert.Equal(overview.Sections, overview.WithTimetable);
        Assert.All(overview.Items, i => Assert.Equal(i.Required, i.Planned));
        var coverage = await Ok<CoverageReport>(admin.GetAsync("/api/v1/timetable/reports/coverage"));
        Assert.Equal(0, coverage.ShortRows);

        // No teacher in two places at once across all timetables in force today.
        var clashes = await InSchoolAsync(async db =>
        {
            var today = TodayIst;
            return await db.TimetablePeriods.Where(p => p.Timetable.IsPublished && p.Timetable.EffectiveFrom <= today && (p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= today) && p.TeacherId != null)
                .GroupBy(p => new { p.TeacherId, p.Day, p.PeriodNumber }).CountAsync(g => g.Count() > 1);
        });
        Assert.Equal(0, clashes);
        var load = await Ok<TeacherLoadReport>(admin.GetAsync("/api/v1/timetable/reports/teacher-load"));
        Assert.All(load.Teachers, t => Assert.True(t.MaxPerDay <= 7, $"{t.Name} has {t.MaxPerDay} in a day"));

        // Class 9 A: the November revision is current and the April timetable ended the day before.
        var nine = await SectionAsync(admin, "Class 9", "A");
        var editor = await Ok<TimetableEditor>(admin.GetAsync($"/api/v1/timetable/sections/{nine.SectionId}"));
        Assert.Equal(["current", "past"], editor.History.Select(h => h.State));
        Assert.Equal(new DateOnly(2026, 11, 15), editor.History[1].EffectiveTo);
        Assert.Empty(editor.Clashes);
    }

    // ---------------- draft → publish ----------------

    [Fact]
    public async Task Drafts_check_teachers_and_clashes_and_publish_as_a_new_version()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var target = await SectionAsync(admin, "Class 8", "B");
        var draft = await Ok<TimetableEditor>(admin.PostAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/draft", new NewDraftRequest("current", null, null), J));
        Assert.Equal("draft", draft.Version!.State);
        Assert.Equal(target.Planned, draft.Cells.Count);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/draft", new NewDraftRequest("empty", null, null), J))).Code);

        var cells = draft.Cells.Select(c => new CellInput(c.Day, c.Period, c.SubjectId, c.TeacherId, c.Room)).ToList();
        var first = cells[0];
        // A teacher who isn't assigned to the subject for this section is refused.
        var stranger = await InSchoolAsync(db => db.Teachers.Where(t => !db.TeacherAssignments.Any(a => a.TeacherId == t.Id && a.SectionId == target.SectionId)).Select(t => t.Id).FirstAsync());
        var (code, body) = await Fail(admin.PutAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/draft",
            new SaveDraftRequest(TodayIst, null, [first with { TeacherId = stranger }, .. cells.Skip(1)]), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("isn't assigned", body);
        // Period 6 on the short Saturday doesn't exist.
        (code, _) = await Fail(admin.PutAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/draft",
            new SaveDraftRequest(TodayIst, null, [.. cells.Where(c => !(c.Day == DayOfWeek.Saturday && c.Period == 6)), new CellInput(DayOfWeek.Saturday, 6, first.SubjectId, null, null)]), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);

        // Moving a period to a slot where its teacher teaches 8 A saves, shows the clash, and can't be published.
        var other = await SectionAsync(admin, "Class 8", "A");
        var otherCells = (await Ok<TimetableEditor>(admin.GetAsync($"/api/v1/timetable/sections/{other.SectionId}"))).Cells;
        var (shared, busySlot) = cells.Where(c => c.TeacherId != null)
            .SelectMany(c => otherCells.Where(o => o.TeacherId == c.TeacherId && !cells.Any(x => x.Day == o.Day && x.Period == o.Period)).Select(o => (c, o))).First();
        var moved = cells.Where(c => c != shared).Append(shared with { Day = busySlot.Day, Period = busySlot.Period }).ToList();
        var from = await NextWorkingDayAsync(TodayIst.AddDays(1));
        var withClash = await Ok<TimetableEditor>(admin.PutAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/draft", new SaveDraftRequest(from, "Clash test", moved), J));
        var clash = Assert.Single(withClash.Clashes);
        Assert.Equal(("teacher", busySlot.Day, busySlot.Period), (clash.Kind, clash.Day, clash.Period));
        (code, body) = await Fail(admin.PostAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/publish", new PublishRequest(from), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("clash", body);

        // A free slot instead: publish from the next working day.
        var days = await Ok<TimetableSettingsView>(admin.GetAsync("/api/v1/timetable/settings"));
        var busyTeacherSlots = await InSchoolAsync(db => db.TimetablePeriods.Where(p => p.TeacherId == shared.TeacherId && p.Timetable.IsPublished && p.Timetable.EffectiveTo == null)
            .Select(p => new { p.Day, p.PeriodNumber }).ToListAsync());
        var freeSlot = days.Days.SelectMany(d => d.Periods.Select(p => (d.Day, p.Number)))
            .First(s => !cells.Any(c => c.Day == s.Day && c.Period == s.Number) && !busyTeacherSlots.Any(b => b.Day == s.Day && b.PeriodNumber == s.Number));
        var fixedCells = cells.Where(c => c != shared).Append(shared with { Day = freeSlot.Day, Period = freeSlot.Number }).ToList();
        var clean = await Ok<TimetableEditor>(admin.PutAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/draft", new SaveDraftRequest(from, "Moved one period", fixedCells), J));
        Assert.Empty(clean.Clashes);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/publish", new PublishRequest(TodayIst.AddDays(-1)), J))).Code);
        var published = await Ok<PublishResult>(admin.PostAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/publish", new PublishRequest(from), J));
        Assert.Equal(["upcoming", "current"], published.Editor.History.Take(2).Select(h => h.State));
        Assert.Equal(from.AddDays(-1), published.Editor.History[1].EffectiveTo);

        // The week of the start date shows the new slot; the timetable's teacher sees it too.
        var week = await Ok<WeekView>(admin.GetAsync($"/api/v1/timetable/sections/{target.SectionId}/week?date={from:yyyy-MM-dd}"));
        var dayOfMove = week.Days.FirstOrDefault(d => d.Day == freeSlot.Day && d.Date >= from && d.Kind == "working");
        if (dayOfMove is not null) Assert.Equal(shared.SubjectId, dayOfMove.Periods.Single(p => p.Period == freeSlot.Number).SubjectId);
        // Only one version can start on a date; an earlier start than the latest is refused.
        await Ok<TimetableEditor>(admin.PostAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/draft", new NewDraftRequest("current", null, from), J));
        (code, body) = await Fail(admin.PostAsJsonAsync($"/api/v1/timetable/sections/{target.SectionId}/publish", new PublishRequest(from), J));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, code);
        Assert.Contains("already published", body);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/timetable/sections/{target.SectionId}/draft")).StatusCode);
    }

    [Fact]
    public async Task Generating_a_draft_for_one_section_avoids_everyone_elses_teachers()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var target = await SectionAsync(admin, "Class 7", "B");
        var result = await Ok<GenerateResult>(admin.PostAsJsonAsync("/api/v1/timetable/generate", new GenerateRequest([target.SectionId], false, null), J));
        Assert.Equal(1, result.Sections);
        Assert.Equal(target.Required, result.PeriodsPlaced);
        Assert.DoesNotContain(result.Unplaced, u => u.Missing > 0);
        var editor = await Ok<TimetableEditor>(admin.GetAsync($"/api/v1/timetable/sections/{target.SectionId}"));
        Assert.Equal("draft", editor.Version!.State);
        Assert.Empty(editor.Clashes);
        Assert.All(editor.Subjects, s => Assert.Equal(s.PeriodsPerWeek, s.Planned));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/timetable/sections/{target.SectionId}/draft")).StatusCode);

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.PostAsJsonAsync("/api/v1/timetable/generate", new GenerateRequest([target.SectionId], false, null), J))).Code);
    }

    // ---------------- who sees what ----------------

    [Fact]
    public async Task Students_and_parents_see_their_own_section_and_teachers_see_their_week()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var kids = await InSchoolAsync(db => db.Students.Where(s => s.LastName == "Parent").ToDictionaryAsync(s => s.FirstName, s => s.Id));
        var aarav = kids["Aarav"];
        var week = await Ok<WeekView>(parent.GetAsync($"/api/v1/timetable/students/{aarav}/week"));
        Assert.StartsWith("Class 6", week.Title);
        Assert.True(week.HasTimetable);
        var saturday = week.Days.Single(d => d.Day == DayOfWeek.Saturday);
        Assert.True(saturday.IsShort);
        if (saturday.Kind == "working") Assert.Equal(5, saturday.Periods.Count);
        Assert.Equal("weekend", week.Days.Single(d => d.Day == DayOfWeek.Sunday).Kind);
        var today = await Ok<TodayView>(parent.GetAsync($"/api/v1/timetable/today?studentId={aarav}"));
        Assert.Equal(TodayIst, today.Date);

        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var nine = await SectionAsync(admin, "Class 9", "A");
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(parent.GetAsync($"/api/v1/timetable/sections/{nine.SectionId}/week"))).Code);
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(parent.GetAsync("/api/v1/timetable/overview"))).Code);
        var stranger = await InSchoolAsync(db => db.Students.Where(s => s.LastName != "Parent").Select(s => s.Id).FirstAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(parent.GetAsync($"/api/v1/timetable/today?studentId={stranger}"))).Code);

        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var own = await InSchoolAsync(db => db.Students.Where(s => s.UserId != null && db.Users.IgnoreQueryFilters().Any(u => u.Id == s.UserId && u.Email == "student@demo-school.in")).Select(s => s.Id).FirstOrDefaultAsync());
        if (own != Guid.Empty) Assert.True((await student.GetAsync($"/api/v1/timetable/today?studentId={own}")).IsSuccessStatusCode);

        // The demo teacher teaches maths in 6 A and 6 B; any staff member can look at another section's week.
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var mine = await Ok<WeekView>(teacher.GetAsync("/api/v1/timetable/my/week"));
        var taught = mine.Days.SelectMany(d => d.Periods).Where(p => !p.IsCover).Select(p => p.Section).Distinct().OrderBy(x => x).ToList();
        Assert.Equal(["Class 6 A", "Class 6 B"], taught);
        Assert.True((await teacher.GetAsync($"/api/v1/timetable/sections/{nine.SectionId}/week")).IsSuccessStatusCode);
        var pdf = await teacher.GetAsync("/api/v1/timetable/my/pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
    }

    // ---------------- substitutions ----------------

    [Fact]
    public async Task Cover_lists_absent_teachers_suggests_free_ones_and_notifies_the_substitute()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var day = await NextWorkingDayAsync(TodayIst.AddDays(1));
        // A teacher with periods that day goes on approved leave.
        var (away, demoTeacher) = await InSchoolAsync(async db =>
        {
            var versions = await db.Timetables.Where(t => t.IsPublished && t.EffectiveFrom <= day && (t.EffectiveTo == null || t.EffectiveTo >= day)).Select(t => t.Id).ToListAsync();
            var demo = await db.Teachers.Where(t => t.Email == "teacher@demo-school.in").Select(t => t.Id).FirstAsync();
            var busiest = await db.TimetablePeriods.Where(p => versions.Contains(p.TimetableId) && p.Day == day.DayOfWeek && p.TeacherId != null && p.TeacherId != demo && p.PeriodNumber <= 5)
                .GroupBy(p => p.TeacherId!.Value).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstAsync();
            var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent);
            var cl = await db.LeaveTypes.FirstAsync(t => t.Code == "CL");
            var admin = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Email == "admin@demo-school.in");
            db.EmployeeLeaves.Add(new EmployeeLeave { EmployeeId = busiest, EmployeeType = EmployeeType.Teacher, LeaveTypeId = cl.Id, AcademicSessionId = session.Id, FromDate = day, ToDate = day,
                Days = 1, Reason = "Test", Status = LeaveStatus.Approved, AppliedByUserId = admin.Id });
            await db.SaveChangesAsync();
            return (busiest, demo);
        });

        var view = await Ok<SubstitutionDay>(admin.GetAsync($"/api/v1/timetable/substitutions?date={day:yyyy-MM-dd}"));
        var absent = Assert.Single(view.Absent, a => a.TeacherId == away);
        Assert.Equal("Casual Leave", absent.Why, ignoreCase: true);
        Assert.NotEmpty(absent.Periods);
        var need = absent.Periods.First(p => p.Cover is null);

        var free = await Ok<List<FreeTeacher>>(admin.GetAsync($"/api/v1/timetable/substitutions/free?periodId={need.TimetablePeriodId}&date={day:yyyy-MM-dd}"));
        Assert.NotEmpty(free);
        Assert.DoesNotContain(free, f => f.TeacherId == away);
        // Nobody suggested is teaching in that period.
        var teachingThen = await InSchoolAsync(db => db.TimetablePeriods.Where(p => p.Timetable.IsPublished && p.Timetable.EffectiveFrom <= day && (p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= day)
            && p.Day == day.DayOfWeek && p.PeriodNumber == need.Period && p.TeacherId != null).Select(p => p.TeacherId!.Value).ToListAsync());
        Assert.DoesNotContain(free, f => teachingThen.Contains(f.TeacherId));
        // Suggestions who teach the section or the subject come first.
        var firstPlain = free.FindIndex(f => !f.TeachesSection && !f.TeachesSubject);
        if (firstPlain >= 0) Assert.DoesNotContain(free.Skip(firstPlain), f => f.TeachesSection || f.TeachesSubject);

        var sub = free.FirstOrDefault(f => f.TeacherId == demoTeacher) ?? free[0];
        var after = await Ok<SubstitutionDay>(admin.PostAsJsonAsync("/api/v1/timetable/substitutions", new AssignSubstituteRequest(need.TimetablePeriodId, day, sub.TeacherId, "On leave"), J));
        Assert.Equal(sub.TeacherId, after.Absent.Single(a => a.TeacherId == away).Periods.Single(p => p.TimetablePeriodId == need.TimetablePeriodId).Cover!.TeacherId);

        // The same substitute can't take another class in that period.
        var sameTime = await InSchoolAsync(db => db.TimetablePeriods.Where(p => p.Timetable.IsPublished && p.Timetable.EffectiveFrom <= day && (p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= day)
            && p.Day == day.DayOfWeek && p.PeriodNumber == need.Period && p.Id != need.TimetablePeriodId && p.TeacherId != null && p.TeacherId != sub.TeacherId).Select(p => p.Id).FirstAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync("/api/v1/timetable/substitutions", new AssignSubstituteRequest(sameTime, day, sub.TeacherId, null), J))).Code);
        // Past dates are refused.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Fail(admin.PostAsJsonAsync("/api/v1/timetable/substitutions",
            new AssignSubstituteRequest(need.TimetablePeriodId, TodayIst.AddDays(-7), sub.TeacherId, null), J))).Code);

        // The section's week and the substitute's week show the cover.
        var sectionWeek = await Ok<WeekView>(admin.GetAsync($"/api/v1/timetable/sections/{need.SectionId}/week?date={day:yyyy-MM-dd}"));
        Assert.Equal(sub.TeacherId, sectionWeek.Days.Single(d => d.Date == day).Periods.Single(p => p.Period == need.Period).Substitute!.TeacherId);
        var subWeek = await Ok<WeekView>(admin.GetAsync($"/api/v1/timetable/teachers/{sub.TeacherId}/week?date={day:yyyy-MM-dd}"));
        Assert.Contains(subWeek.Days.Single(d => d.Date == day).Periods, p => p.IsCover && p.SectionId == need.SectionId && p.Period == need.Period);
        var awayWeek = await Ok<WeekView>(admin.GetAsync($"/api/v1/timetable/teachers/{away}/week?date={day:yyyy-MM-dd}"));
        Assert.True(awayWeek.Days.Single(d => d.Date == day).Periods.Single(p => p.TimetablePeriodId == need.TimetablePeriodId).IsCoveredByOther);
        if (sub.TeacherId == demoTeacher)
            Assert.True(await InSchoolAsync(db => db.Notifications.AnyAsync(n => n.Type == "SUBSTITUTION_ASSIGNED" && n.DataJson!.Contains(need.TimetablePeriodId.ToString()))));

        // Cancel.
        var coverId = after.Absent.Single(a => a.TeacherId == away).Periods.Single(p => p.TimetablePeriodId == need.TimetablePeriodId).Cover!.Id;
        var cancelled = await Ok<SubstitutionDay>(admin.DeleteAsync($"/api/v1/timetable/substitutions/{coverId}"));
        Assert.Null(cancelled.Absent.Single(a => a.TeacherId == away).Periods.Single(p => p.TimetablePeriodId == need.TimetablePeriodId).Cover);

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await Fail(teacher.PostAsJsonAsync("/api/v1/timetable/substitutions", new AssignSubstituteRequest(need.TimetablePeriodId, day, demoTeacher, null), J))).Code);
    }

    [Fact]
    public async Task A_substitute_may_mark_the_period_they_cover_in_period_wise_schools()
    {
        var today = TodayIst;
        if (today.DayOfWeek == DayOfWeek.Sunday || today != await NextWorkingDayAsync(today)) return;   // needs today to be a school day
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var settings = await Ok<AttendanceSettings>(admin.GetAsync("/api/v1/attendance/settings"));
        await Ok<AttendanceSettings>(admin.PutAsJsonAsync("/api/v1/attendance/settings", settings with { Mode = AttendanceMode.PeriodWise }, J));
        try
        {
            // A period in a section the demo teacher doesn't teach, when the demo teacher is free.
            var (periodId, sectionId, number, subjectId) = await InSchoolAsync(async db =>
            {
                var demo = await db.Teachers.Where(t => t.Email == "teacher@demo-school.in").Select(t => t.Id).FirstAsync();
                var inForce = db.TimetablePeriods.Where(p => p.Timetable.IsPublished && p.Timetable.EffectiveFrom <= today && (p.Timetable.EffectiveTo == null || p.Timetable.EffectiveTo >= today) && p.Day == today.DayOfWeek);
                var demoBusy = await inForce.Where(p => p.TeacherId == demo).Select(p => p.PeriodNumber).ToListAsync();
                var covering = await db.SubstituteAssignments.Where(c => c.Date == today && c.SubstituteTeacherId == demo).Select(c => c.PeriodNumber).ToListAsync();
                var taught = await db.TeacherAssignments.Where(a => a.TeacherId == demo).Select(a => a.SectionId).Distinct().ToListAsync();
                var p = await inForce.Where(p => p.TeacherId != null && p.TeacherId != demo && p.PeriodNumber <= 5 && !demoBusy.Contains(p.PeriodNumber) && !covering.Contains(p.PeriodNumber)
                        && !taught.Contains(p.Timetable.SectionId) && !db.SubstituteAssignments.Any(c => c.TimetablePeriodId == p.Id && c.Date == today)
                        && db.StudentEnrollments.Any(e => e.SectionId == p.Timetable.SectionId && e.IsCurrent))
                    .Select(p => new { p.Id, p.Timetable.SectionId, p.PeriodNumber, p.SubjectId }).FirstAsync();
                return (p.Id, p.SectionId, p.PeriodNumber, p.SubjectId!.Value);
            });
            // Before the cover, the section isn't the demo teacher's at all.
            Assert.Equal(HttpStatusCode.NotFound, (await Fail(teacher.GetAsync($"/api/v1/attendance/register?sectionId={sectionId}&date={today:yyyy-MM-dd}&period={number}"))).Code);

            await Ok<SubstitutionDay>(admin.PostAsJsonAsync("/api/v1/timetable/substitutions", new AssignSubstituteRequest(periodId, today, await InSchoolAsync(db =>
                db.Teachers.Where(t => t.Email == "teacher@demo-school.in").Select(t => t.Id).FirstAsync()), "Test cover"), J));
            var sheet = await Ok<AttendanceSheet>(teacher.GetAsync($"/api/v1/attendance/register?sectionId={sectionId}&date={today:yyyy-MM-dd}&period={number}"));
            Assert.True(sheet.CanEdit, sheet.LockedReason);
            Assert.Equal(subjectId, sheet.SubjectId);                       // suggested from the timetable
            Assert.Equal([subjectId], sheet.Subjects.Select(s => s.SubjectId));
            var saved = await Ok<AttendanceSheet>(teacher.PostAsJsonAsync("/api/v1/attendance/register", new SaveRegisterRequest(sectionId, today, number, subjectId,
                sheet.Students.Select(s => new MarkItem(s.StudentId, AttendanceStatus.Present, null, null)).ToList(), null), J));
            Assert.True(saved.IsMarked);
            var sections = await Ok<SectionsForDate>(teacher.GetAsync($"/api/v1/attendance/sections?date={today:yyyy-MM-dd}"));
            Assert.Contains(sections.Sections, s => s.SectionId == sectionId && s.CanMark);
            // Another period of the same section is still not theirs.
            var otherPeriod = number == 1 ? 2 : 1;
            Assert.Equal(HttpStatusCode.NotFound, (await Fail(teacher.GetAsync($"/api/v1/attendance/register?sectionId={sectionId}&date={today:yyyy-MM-dd}&period={otherPeriod}"))).Code);
        }
        finally
        {
            await Ok<AttendanceSettings>(admin.PutAsJsonAsync("/api/v1/attendance/settings", settings, J));
        }
    }

    // ---------------- academic calendar ----------------

    [Fact]
    public async Task Academic_calendar_adds_exams_and_a_childs_papers_and_fee_due_dates()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var office = await Ok<CalendarView>(admin.GetAsync("/api/v1/calendar/academic?from=2026-04-01&to=2027-03-31"));
        Assert.Contains(office.Entries, e => e.Kind == "exam");
        Assert.Contains(office.Entries, e => e.Kind == "holiday");
        Assert.DoesNotContain(office.Entries, e => e.Kind is "fee" or "paper");

        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var aarav = await InSchoolAsync(db => db.Students.Where(s => s.FirstName == "Aarav" && s.LastName == "Parent").Select(s => s.Id).FirstAsync());
        var mine = await Ok<CalendarView>(parent.GetAsync($"/api/v1/calendar/academic?from=2026-04-01&to=2027-03-31&studentId={aarav}"));
        Assert.Contains(mine.Entries, e => e.Kind == "paper");
        Assert.Equal(4, mine.Entries.Count(e => e.Kind == "fee"));            // four quarterly installments
        Assert.DoesNotContain(mine.Entries, e => e.Kind == "exam");
        var stranger = await InSchoolAsync(db => db.Students.Where(s => s.LastName != "Parent").Select(s => s.Id).FirstAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await Fail(parent.GetAsync($"/api/v1/calendar/academic?from=2026-04-01&to=2027-03-31&studentId={stranger}"))).Code);

        var pdf = await parent.GetAsync("/api/v1/calendar/academic/pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.True((await pdf.Content.ReadAsByteArrayAsync()).Length > 5000);
    }
}
