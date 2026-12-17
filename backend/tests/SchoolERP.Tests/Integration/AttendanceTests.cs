using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Mobile;
using SchoolERP.Application.People;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 6: student registers (marking, cut-off lock, reopen, corrections), period-wise attendance, student leave,
/// reports and scoping, staff attendance with self check-in and geofence, staff leave with balances.
/// Demo seed: Demo Teacher is class teacher of 6 A and teaches 6 A/6 B; the last 40 working days are marked (not today).
/// The fixture makes every day a working day and removes nearby holidays so the tests don't depend on the date they run.
/// </summary>
public class AttendanceTests(ApiFactory api) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;
    private HttpClient _admin = null!;
    private DateOnly _today;

    public async Task InitializeAsync()
    {
        _admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var timings = (await _admin.GetFromJsonAsync<SchoolTimings>("/api/v1/school/timings", J))!;
        (await _admin.PutAsJsonAsync("/api/v1/school/timings", timings with { WorkingDays = Enum.GetValues<DayOfWeek>().ToList(), HalfDays = [] }, J)).EnsureSuccessStatusCode();
        _today = (await _admin.GetFromJsonAsync<SectionsForDate>("/api/v1/attendance/sections", J))!.Date;
        foreach (var h in (await _admin.GetFromJsonAsync<List<HolidayItem>>("/api/v1/calendar/holidays", J))!
                     .Where(h => h.ToDate >= _today.AddDays(-10) && h.FromDate <= _today.AddDays(45)))
            (await _admin.DeleteAsync($"/api/v1/calendar/holidays/{h.Id}")).EnsureSuccessStatusCode();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Guid> SectionAsync(string cls, string sec) =>
        (await _admin.GetFromJsonAsync<SectionsForDate>("/api/v1/attendance/sections", J))!.Sections.Single(s => s.ClassName == cls && s.SectionName == sec).SectionId;

    private static SaveRegisterRequest Request(AttendanceSheet sheet, IDictionary<Guid, AttendanceStatus>? overrides = null, string? reason = null, Guid? subject = null) =>
        new(sheet.SectionId, sheet.Date, sheet.PeriodNumber, subject,
            sheet.Students.Select(s => new MarkItem(s.StudentId, overrides?.TryGetValue(s.StudentId, out var o) == true ? o : s.Suggested, null, null)).ToList(), reason);

    private static async Task<AttendanceSheet> SheetAsync(HttpClient c, Guid section, DateOnly date, int period = 0) =>
        (await c.GetFromJsonAsync<AttendanceSheet>($"/api/v1/attendance/register?sectionId={section}&date={date:yyyy-MM-dd}&period={period}", J))!;

    private static async Task<string> ErrorAsync(HttpResponseMessage res) => await res.Content.ReadAsStringAsync();

    private async Task SetSettingsAsync(Func<AttendanceSettings, AttendanceSettings> change)
    {
        var current = (await _admin.GetFromJsonAsync<AttendanceSettings>("/api/v1/attendance/settings", J))!;
        (await _admin.PutAsJsonAsync("/api/v1/attendance/settings", change(current), J)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Teacher_marks_own_class_then_cut_off_locks_until_office_reopens()
    {
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        await SetSettingsAsync(s => s with { TeacherCutoffTime = null });      // independent of the time the test runs
        var mine = (await teacher.GetFromJsonAsync<SectionsForDate>("/api/v1/attendance/sections", J))!;
        Assert.Equal(["Class 6 A", "Class 6 B"], mine.Sections.Select(s => $"{s.ClassName} {s.SectionName}"));
        Assert.True(mine.Sections[0].CanMark && mine.Sections[0].IsClassTeacher);
        Assert.False(mine.Sections[1].CanMark);                      // daily mode: only 6 B's class teacher (or the office)

        var sixA = mine.Sections[0].SectionId;
        var sheet = await SheetAsync(teacher, sixA, _today);
        Assert.Equal(18, sheet.Students.Count);
        Assert.False(sheet.IsMarked);
        Assert.True(sheet.CanEdit);
        Assert.All(sheet.Students, s => Assert.Equal(AttendanceStatus.Present, s.Suggested));

        // Every student must be marked.
        var partial = Request(sheet) with { Entries = Request(sheet).Entries.Skip(1).ToList() };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync("/api/v1/attendance/register", partial, J)).StatusCode);

        var aarav = sheet.Students.Single(s => s.FullName == "Aarav Parent").StudentId;
        var other = sheet.Students[5].StudentId;
        var res = await teacher.PostAsJsonAsync("/api/v1/attendance/register",
            Request(sheet, new Dictionary<Guid, AttendanceStatus> { [aarav] = AttendanceStatus.Absent, [other] = AttendanceStatus.Late }), J);
        Assert.True(res.IsSuccessStatusCode, await ErrorAsync(res));
        var saved = (await res.Content.ReadFromJsonAsync<AttendanceSheet>(J))!;
        Assert.True(saved.IsMarked);
        Assert.Equal("Demo Teacher", saved.MarkedByName);

        // The demo parent is told (queued for push); saving again doesn't notify twice.
        (await teacher.PostAsJsonAsync("/api/v1/attendance/register", Request(saved), J)).EnsureSuccessStatusCode();
        using (var scope = api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var notices = await db.Notifications.IgnoreQueryFilters().Where(n => n.Type == "STUDENT_ABSENT" && n.DataJson!.Contains(aarav.ToString())).ToListAsync();
            var notice = Assert.Single(notices);
            Assert.Contains("Aarav Parent", notice.Body);
            Assert.True(await db.NotificationLogs.IgnoreQueryFilters().AnyAsync(l => l.NotificationId == notice.Id && l.Status == DeliveryStatus.Queued));
        }

        // Not allowed: 6 B (not class teacher) and Class 10 A (not taught: invisible).
        var sixB = mine.Sections[1].SectionId;
        var sixBSheet = await SheetAsync(_admin, sixB, _today);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync("/api/v1/attendance/register", Request(sixBSheet), J)).StatusCode);
        var tenA = await SectionAsync("Class 10", "A");
        Assert.Equal(HttpStatusCode.NotFound, (await teacher.GetAsync($"/api/v1/attendance/register?sectionId={tenA}&period=0")).StatusCode);

        // Cut-off passed → teacher locked out of changes.
        await SetSettingsAsync(s => s with { TeacherCutoffTime = new TimeOnly(0, 0) });
        try
        {
            var locked = await SheetAsync(teacher, sixA, _today);
            Assert.False(locked.CanEdit);
            Assert.Contains("Locked", locked.LockedReason);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync("/api/v1/attendance/register", Request(locked), J)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await teacher.PostAsJsonAsync("/api/v1/attendance/register/reopen", new ReopenRegisterRequest(sixA, _today, 0), J)).StatusCode);

            // Office reopens; the teacher may change again, with a reason, and the log records who authorised it.
            var reopened = (await (await _admin.PostAsJsonAsync("/api/v1/attendance/register/reopen", new ReopenRegisterRequest(sixA, _today, 0), J))
                .Content.ReadFromJsonAsync<AttendanceSheet>(J))!;
            Assert.NotNull(reopened.ReopenedUntil);
            var again = await SheetAsync(teacher, sixA, _today);
            Assert.True(again.CanEdit && again.NeedsReason);
            var fix = Request(again, new Dictionary<Guid, AttendanceStatus> { [aarav] = AttendanceStatus.Late });
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync("/api/v1/attendance/register", fix, J)).StatusCode);
            (await teacher.PostAsJsonAsync("/api/v1/attendance/register", fix with { Reason = "Arrived at 9:10 with a note" }, J)).EnsureSuccessStatusCode();

            var log = (await _admin.GetFromJsonAsync<List<CorrectionItem>>($"/api/v1/attendance/corrections?sectionId={sixA}&date={_today:yyyy-MM-dd}", J))!;
            var entry = log.First(l => l.StudentId == aarav);
            Assert.Equal((AttendanceStatus.Absent, AttendanceStatus.Late), (entry.PreviousStatus, entry.NewStatus));
            Assert.Equal(("Demo Teacher", "Demo School Admin"), (entry.ChangedBy, entry.AuthorizedBy));
        }
        finally { await SetSettingsAsync(s => s with { TeacherCutoffTime = new TimeOnly(11, 0) }); }
    }

    [Fact]
    public async Task Office_corrects_past_days_with_a_reason_and_holidays_and_future_are_rejected()
    {
        var sixB = await SectionAsync("Class 6", "B");
        var pastDay = (await _admin.GetFromJsonAsync<SectionsForDate>($"/api/v1/attendance/sections?date={_today.AddDays(-1):yyyy-MM-dd}", J))!;
        var date = pastDay.Date;
        var sheet = await SheetAsync(_admin, sixB, date);
        if (!sheet.IsMarked) (await _admin.PostAsJsonAsync("/api/v1/attendance/register", Request(sheet), J)).EnsureSuccessStatusCode();
        sheet = await SheetAsync(_admin, sixB, date);
        Assert.True(sheet.CanEdit && sheet.NeedsReason);

        var pupil = sheet.Students[2];
        var newStatus = pupil.Status == AttendanceStatus.Absent ? AttendanceStatus.Present : AttendanceStatus.Absent;
        var change = Request(sheet, new Dictionary<Guid, AttendanceStatus> { [pupil.StudentId] = newStatus });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _admin.PostAsJsonAsync("/api/v1/attendance/register", change, J)).StatusCode);
        (await _admin.PostAsJsonAsync("/api/v1/attendance/register", change with { Reason = "Register entry error" }, J)).EnsureSuccessStatusCode();
        var log = (await _admin.GetFromJsonAsync<List<CorrectionItem>>($"/api/v1/attendance/corrections?sectionId={sixB}&date={date:yyyy-MM-dd}", J))!;
        Assert.Contains(log, l => l.StudentId == pupil.StudentId && l.NewStatus == newStatus && l.Reason == "Register entry error");

        // Teachers can't touch earlier days.
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var sixA = await SectionAsync("Class 6", "A");
        var teacherPast = await SheetAsync(teacher, sixA, date);
        Assert.False(teacherPast.CanEdit);
        Assert.Contains("office", teacherPast.LockedReason);

        var future = await SheetAsync(_admin, sixB, _today.AddDays(3));
        Assert.False(future.CanEdit);
        Assert.Contains("future", future.LockedReason);

        var session = (await _admin.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!.Single(s => s.IsCurrent);
        var holidayDate = _today.AddDays(-5);
        (await _admin.PostAsJsonAsync("/api/v1/calendar/holidays", new SaveHolidayRequest(session.Id, "Test Holiday", holidayDate, holidayDate), J)).EnsureSuccessStatusCode();
        var holiday = await SheetAsync(_admin, sixB, holidayDate);
        Assert.False(holiday.IsWorkingDay || holiday.CanEdit);
        Assert.Equal("Test Holiday", holiday.HolidayName);
    }

    [Fact]
    public async Task Period_wise_schools_derive_the_day_from_periods()
    {
        var tenA = await SectionAsync("Class 10", "A");
        await SetSettingsAsync(s => s with { Mode = AttendanceMode.PeriodWise, PeriodsPerDay = 8 });
        try
        {
            var p1 = await SheetAsync(_admin, tenA, _today, 1);
            Assert.True(p1.Subjects.Count >= 3);
            var x = p1.Students[0].StudentId;
            var y = p1.Students[1].StudentId;
            var sci = p1.Subjects.Single(s => s.Code == "SCI").SubjectId;

            // A day register isn't allowed in period-wise mode, and a period needs a subject.
            var daySheet = await SheetAsync(_admin, tenA, _today, 0);
            Assert.False(daySheet.CanEdit);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _admin.PostAsJsonAsync("/api/v1/attendance/register", Request(daySheet), J)).StatusCode);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _admin.PostAsJsonAsync("/api/v1/attendance/register", Request(p1), J)).StatusCode);

            for (var period = 1; period <= 3; period++)
            {
                var sheet = await SheetAsync(_admin, tenA, _today, period);
                var marks = new Dictionary<Guid, AttendanceStatus> { [y] = AttendanceStatus.Absent, [x] = period == 3 ? AttendanceStatus.Present : AttendanceStatus.Absent };
                var res = await _admin.PostAsJsonAsync("/api/v1/attendance/register", Request(sheet, marks, subject: sci), J);
                Assert.True(res.IsSuccessStatusCode, await ErrorAsync(res));
            }
            var day = (await _admin.GetFromJsonAsync<SectionsForDate>("/api/v1/attendance/sections", J))!.Sections.Single(s => s.SectionId == tenA);
            Assert.Equal(3, day.PeriodsMarked);
            Assert.Equal((1, 1), (day.Absent, day.HalfDay));                 // y absent all day; x present 1 of 3 periods → half day

            var tenAStudents = await _admin.GetFromJsonAsync<StudentAttendanceSummary>($"/api/v1/attendance/students/{x}?from={_today:yyyy-MM-dd}&to={_today:yyyy-MM-dd}", J);
            Assert.Equal(AttendanceStatus.HalfDay, tenAStudents!.Days.Single().Status);
        }
        finally { await SetSettingsAsync(s => s with { Mode = AttendanceMode.Daily }); }
    }

    [Fact]
    public async Task Parent_applies_for_leave_class_teacher_approves_and_absences_become_leave()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var children = (await parent.GetFromJsonAsync<List<ChildSummary>>("/api/v1/me/children", J))!;
        var aarav = children.Single(c => c.FullName == "Aarav Parent").StudentId;
        var diya = children.Single(c => c.FullName == "Diya Parent").StudentId;

        // The office marks Aarav absent two days ago; the parent then sends a (back-dated) leave note.
        var sixA = await SectionAsync("Class 6", "A");
        var date = _today.AddDays(-2);
        var sheet = await SheetAsync(_admin, sixA, date);
        (await _admin.PostAsJsonAsync("/api/v1/attendance/register", Request(sheet, new Dictionary<Guid, AttendanceStatus> { [aarav] = AttendanceStatus.Absent },
            sheet.IsMarked ? "Correction for test" : null), J)).EnsureSuccessStatusCode();

        var apply = new ApplyStudentLeaveRequest(aarav, date, date, "Fever");
        var res = await parent.PostAsJsonAsync("/api/v1/attendance/leave-requests", apply, J);
        Assert.True(res.IsSuccessStatusCode, await ErrorAsync(res));
        var leave = (await res.Content.ReadFromJsonAsync<StudentLeaveItem>(J))!;
        Assert.Equal((LeaveStatus.Pending, 1, "Demo Parent"), (leave.Status, leave.Days, leave.AppliedByName));
        Assert.False(leave.CanReview);                                       // not one's own
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await parent.PostAsJsonAsync("/api/v1/attendance/leave-requests", apply, J)).StatusCode);   // overlap
        Assert.Equal(HttpStatusCode.Forbidden, (await student.PostAsJsonAsync("/api/v1/attendance/leave-requests", apply with { FromDate = _today.AddDays(9), ToDate = _today.AddDays(9) }, J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await parent.PostAsJsonAsync("/api/v1/attendance/leave-requests",
            apply with { FromDate = _today.AddDays(-20), ToDate = _today.AddDays(-20) }, J)).StatusCode);    // older than 7 days

        // Class teacher sees and approves it.
        var queue = (await teacher.GetFromJsonAsync<PagedResult<StudentLeaveItem>>("/api/v1/attendance/leave-requests?status=Pending", J))!;
        Assert.Contains(queue.Items, i => i.Id == leave.Id && i.CanReview);
        Assert.DoesNotContain(queue.Items, i => i.StudentId == diya);         // Diya isn't in the teacher's class
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync($"/api/v1/attendance/leave-requests/{leave.Id}/reject", new ReviewRequest(null), J)).StatusCode);
        var approved = (await (await teacher.PostAsJsonAsync($"/api/v1/attendance/leave-requests/{leave.Id}/approve", new ReviewRequest("Get well soon"), J))
            .Content.ReadFromJsonAsync<StudentLeaveItem>(J))!;
        Assert.Equal((LeaveStatus.Approved, "Demo Teacher"), (approved.Status, approved.ReviewedByName));
        var after = await SheetAsync(_admin, sixA, date);
        Assert.Equal(AttendanceStatus.Leave, after.Students.Single(s => s.StudentId == aarav).Status);
        var log = (await _admin.GetFromJsonAsync<List<CorrectionItem>>($"/api/v1/attendance/corrections?sectionId={sixA}&date={date:yyyy-MM-dd}", J))!;
        Assert.Contains(log, l => l.StudentId == aarav && l.NewStatus == AttendanceStatus.Leave && l.Reason == "Leave request approved");

        // Approved leave for today pre-fills "Leave" on an unmarked register.
        var todayLeave = (await (await parent.PostAsJsonAsync("/api/v1/attendance/leave-requests", new ApplyStudentLeaveRequest(diya, _today, _today, "Wedding in family"), J))
            .Content.ReadFromJsonAsync<StudentLeaveItem>(J))!;
        (await _admin.PostAsJsonAsync($"/api/v1/attendance/leave-requests/{todayLeave.Id}/approve", new ReviewRequest(null), J)).EnsureSuccessStatusCode();
        var twoA = await SectionAsync("Class 2", "A");
        var row = (await SheetAsync(_admin, twoA, _today)).Students.Single(s => s.StudentId == diya);
        Assert.True(row.OnApprovedLeave);
        Assert.Equal(AttendanceStatus.Leave, row.Suggested);

        // The parent can cancel a pending request but not someone else's.
        var pending = (await (await parent.PostAsJsonAsync("/api/v1/attendance/leave-requests", new ApplyStudentLeaveRequest(aarav, _today.AddDays(10), _today.AddDays(11), "Trip"), J))
            .Content.ReadFromJsonAsync<StudentLeaveItem>(J))!;
        Assert.Equal(2, pending.Days);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsync($"/api/v1/attendance/leave-requests/{pending.Id}/cancel", null)).StatusCode);
        var cancelled = (await (await parent.PostAsync($"/api/v1/attendance/leave-requests/{pending.Id}/cancel", null)).Content.ReadFromJsonAsync<StudentLeaveItem>(J))!;
        Assert.Equal(LeaveStatus.Cancelled, cancelled.Status);
    }

    [Fact]
    public async Task Summaries_and_reports_respect_scope()
    {
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var me = (await student.GetFromJsonAsync<StudentDashboard>("/api/v1/me/student-dashboard", J))!;
        Assert.DoesNotContain(me.ComingSoon, m => m.Key == "attendance");
        Assert.NotNull(me.Attendance);
        Assert.True(me.Attendance!.Session.Marked >= 30 && me.Attendance.Session.Percentage > 50);
        Assert.Equal(75m, me.Attendance.Threshold);

        var summary = (await student.GetFromJsonAsync<StudentAttendanceSummary>($"/api/v1/attendance/students/{me.StudentId}", J))!;
        Assert.Equal(DateTime.DaysInMonth(_today.Year, _today.Month), summary.Days.Count);
        var stranger = (await _admin.GetFromJsonAsync<PagedResult<StudentListItem>>("/api/v1/students?search=2026/0060", J))!.Items.Single();
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/api/v1/attendance/students/{stranger.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await student.GetAsync($"/api/v1/attendance/students/{stranger.Id}")).StatusCode);

        var yesterday = _today.AddDays(-1);
        var all = (await _admin.GetFromJsonAsync<DailyReport>($"/api/v1/attendance/reports/daily?date={yesterday:yyyy-MM-dd}", J))!;
        Assert.Equal(7, all.Sections.Count(s => s.Strength > 0));
        var own = (await teacher.GetFromJsonAsync<DailyReport>($"/api/v1/attendance/reports/daily?date={yesterday:yyyy-MM-dd}", J))!;
        Assert.Equal(2, own.Sections.Count);

        var tenA = await SectionAsync("Class 10", "A");
        Assert.Equal(HttpStatusCode.NotFound, (await teacher.GetAsync($"/api/v1/attendance/reports/monthly?sectionId={tenA}&year={_today.Year}&month={_today.Month}")).StatusCode);
        var month = (await _admin.GetFromJsonAsync<MonthlyRegister>($"/api/v1/attendance/reports/monthly?sectionId={tenA}&year={yesterday.Year}&month={yesterday.Month}", J))!;
        Assert.Equal(20, month.Students.Count);
        Assert.Equal(DateTime.DaysInMonth(yesterday.Year, yesterday.Month), month.Days.Count);
        var export = await _admin.GetAsync($"/api/v1/attendance/reports/monthly/export?sectionId={tenA}&year={yesterday.Year}&month={yesterday.Month}");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", export.Content.Headers.ContentType!.MediaType);

        var low = (await _admin.GetFromJsonAsync<LowAttendanceReport>("/api/v1/attendance/reports/low", J))!;
        Assert.True(low.Students.Count >= 7, $"expected the seeded low-attendance pupils, got {low.Students.Count}");
        Assert.All(low.Students, s => Assert.True(s.Counts.Percentage < 75));
        var ownLow = (await teacher.GetFromJsonAsync<LowAttendanceReport>("/api/v1/attendance/reports/low", J))!;
        Assert.All(ownLow.Students, s => Assert.Equal("Class 6", s.ClassName));
        Assert.Equal(HttpStatusCode.Forbidden, (await parent.GetAsync("/api/v1/attendance/reports/low")).StatusCode);
    }

    [Fact]
    public async Task Staff_check_in_geofence_leave_and_balances()
    {
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var librarian = await api.ClientForAsync(Demo, "library@demo-school.in");
        var principal = await api.ClientForAsync(Demo, "principal@demo-school.in");

        var day = (await _admin.GetFromJsonAsync<StaffDaySheet>("/api/v1/staff-attendance", J))!;
        Assert.True(day.Employees.Count >= 12, $"{day.Employees.Count} employees");   // 8 + 4 originally; the Phase 11 seed adds subject teachers
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/v1/staff-attendance")).StatusCode);

        // Self check-in.
        var mine = (await teacher.GetFromJsonAsync<MyStaffDay>("/api/v1/me/staff", J))!;
        Assert.True(mine.SelfCheckInEnabled && mine.CheckIn is null);
        var checkedIn = (await (await teacher.PostAsJsonAsync("/api/v1/me/staff/check-in", new LocationRequest(null, null), J)).Content.ReadFromJsonAsync<MyStaffDay>(J))!;
        Assert.NotNull(checkedIn.CheckIn);
        Assert.Contains(checkedIn.Status, new AttendanceStatus?[] { AttendanceStatus.Present, AttendanceStatus.Late });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync("/api/v1/me/staff/check-in", new LocationRequest(null, null), J)).StatusCode);

        // Campus geofence (Zirakpur): no location or far away → refused; on campus → accepted.
        await SetSettingsAsync(s => s with { CampusLatitude = 30.6425m, CampusLongitude = 76.8173m, CampusRadiusMeters = 200 });
        try
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, (await librarian.PostAsJsonAsync("/api/v1/me/staff/check-in", new LocationRequest(null, null), J)).StatusCode);
            var far = await librarian.PostAsJsonAsync("/api/v1/me/staff/check-in", new LocationRequest(30.7333m, 76.7794m), J);   // Chandigarh, ~10 km
            Assert.Equal(HttpStatusCode.UnprocessableEntity, far.StatusCode);
            Assert.Contains("km from school", await far.Content.ReadAsStringAsync());
            (await librarian.PostAsJsonAsync("/api/v1/me/staff/check-in", new LocationRequest(30.6430m, 76.8170m), J)).EnsureSuccessStatusCode();
        }
        finally { await SetSettingsAsync(s => s with { CampusLatitude = null, CampusLongitude = null, CampusRadiusMeters = null }); }

        // Leave balances: seeded one approved CL day.
        var leave = (await teacher.GetFromJsonAsync<MyLeave>("/api/v1/me/leave", J))!;
        var cl = leave.Balances.Single(b => b.Code == "CL");
        Assert.Equal((12m, 1m, 11m), (cl.Quota!.Value, cl.Used, cl.Available!.Value));
        var elType = leave.LeaveTypes.Single(t => t.Code == "EL");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync("/api/v1/me/leave",
            new ApplyStaffLeaveRequest(elType.Id, _today.AddDays(5), _today.AddDays(20), false, "Long trip"), J)).StatusCode);     // 16 days > 15
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await teacher.PostAsJsonAsync("/api/v1/me/leave",
            new ApplyStaffLeaveRequest(elType.Id, _today.AddDays(5), _today.AddDays(5), true, "Half"), J)).StatusCode);            // EL: no half days

        var from = _today.AddDays(14);
        var res = await teacher.PostAsJsonAsync("/api/v1/me/leave", new ApplyStaffLeaveRequest(cl.LeaveTypeId, from, from.AddDays(1), false, "Sister's wedding"), J);
        Assert.True(res.IsSuccessStatusCode, await ErrorAsync(res));
        var app = (await res.Content.ReadFromJsonAsync<StaffLeaveItem>(J))!;
        Assert.Equal((2m, LeaveStatus.Pending), (app.Days, app.Status));
        Assert.Equal(9m, (await teacher.GetFromJsonAsync<MyLeave>("/api/v1/me/leave", J))!.Balances.Single(b => b.Code == "CL").Available);

        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.PostAsJsonAsync($"/api/v1/staff-leave/{app.Id}/approve", new ReviewRequest(null), J)).StatusCode);
        var approved = (await (await principal.PostAsJsonAsync($"/api/v1/staff-leave/{app.Id}/approve", new ReviewRequest("Approved"), J)).Content.ReadFromJsonAsync<StaffLeaveItem>(J))!;
        Assert.Equal((LeaveStatus.Approved, "Demo Principal"), (approved.Status, approved.ReviewedByName));
        var onLeaveDay = (await _admin.GetFromJsonAsync<StaffDaySheet>($"/api/v1/staff-attendance?date={from:yyyy-MM-dd}", J))!.Employees.Single(e => e.EmployeeId == app.EmployeeId);
        Assert.Equal((AttendanceStatus.Leave, "CL"), (onLeaveDay.Status!.Value, onLeaveDay.LeaveCode));

        // Cancelling approved future leave removes it from attendance.
        (await teacher.PostAsync($"/api/v1/me/leave/{app.Id}/cancel", null)).EnsureSuccessStatusCode();
        Assert.Null((await _admin.GetFromJsonAsync<StaffDaySheet>($"/api/v1/staff-attendance?date={from:yyyy-MM-dd}", J))!.Employees.Single(e => e.EmployeeId == app.EmployeeId).Status);

        // The librarian's seeded sick leave: rejecting needs a reason.
        var pending = (await principal.GetFromJsonAsync<PagedResult<StaffLeaveItem>>("/api/v1/staff-leave?status=Pending", J))!.Items.Single(i => i.LeaveCode == "SL");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await principal.PostAsJsonAsync($"/api/v1/staff-leave/{pending.Id}/reject", new ReviewRequest(""), J)).StatusCode);
        (await principal.PostAsJsonAsync($"/api/v1/staff-leave/{pending.Id}/reject", new ReviewRequest("Exams that week; please move it"), J)).EnsureSuccessStatusCode();

        // Leave types and balance adjustments.
        var ml = (await (await _admin.PostAsJsonAsync("/api/v1/leave-types", new SaveLeaveTypeRequest("ml", "Maternity Leave", 180, true, false, null, true), J))
            .Content.ReadFromJsonAsync<LeaveTypeItem>(J))!;
        Assert.Equal("ML", ml.Code);
        Assert.Equal(HttpStatusCode.Conflict, (await _admin.PostAsJsonAsync("/api/v1/leave-types", new SaveLeaveTypeRequest("ML", "Dup", 1, true, false, null, true), J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await _admin.DeleteAsync($"/api/v1/leave-types/{cl.LeaveTypeId}")).StatusCode);   // in use
        Assert.Equal(HttpStatusCode.NoContent, (await _admin.DeleteAsync($"/api/v1/leave-types/{ml.Id}")).StatusCode);

        var adjusted = (await (await _admin.PostAsJsonAsync("/api/v1/staff-leave/adjustments",
            new AdjustBalanceRequest(app.EmployeeId, EmployeeType.Teacher, cl.LeaveTypeId, 2, "Carried forward from 2025-26"), J)).Content.ReadFromJsonAsync<List<LeaveBalance>>(J))!;
        Assert.Equal(13m, adjusted.Single(b => b.Code == "CL").Available);

        var monthly = await _admin.GetAsync($"/api/v1/staff-attendance/monthly/export?year={_today.Year}&month={_today.Month}");
        Assert.Equal(HttpStatusCode.OK, monthly.StatusCode);
    }
}
