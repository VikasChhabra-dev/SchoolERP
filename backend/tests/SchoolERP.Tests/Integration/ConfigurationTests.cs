using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Identity;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Tests.Integration;

/// <summary>Phase 3 school configuration against real PostgreSQL. Uses the seeded DEMO school (session 2026-27).</summary>
public class ConfigurationTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;
    private Task<HttpClient> Admin() => api.ClientForAsync(Demo, "admin@demo-school.in");
    private Task<HttpClient> Teacher() => api.ClientForAsync(Demo, "teacher@demo-school.in");

    private static async Task<T> Read<T>(HttpResponseMessage r) => (await r.Content.ReadFromJsonAsync<T>(J))!;

    private async Task<AcademicSessionItem> CurrentSession(HttpClient c) =>
        (await c.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!.Single(s => s.IsCurrent);

    // ---------------- Profile & logo ----------------

    [Fact]
    public async Task Profile_can_be_read_by_members_and_edited_by_admins_only()
    {
        var admin = await Admin();
        var teacher = await Teacher();

        var profile = await teacher.GetFromJsonAsync<SchoolProfile>("/api/v1/school", J);
        Assert.Equal("Demo Public School", profile!.Name);

        var update = new UpdateSchoolProfileRequest("Demo Public School, Zirakpur", Board.CBSE, "CBSE/1630001", "Sector 20", "VIP Road",
            "Zirakpur", "Punjab", "140603", "+911762000000", "office@demo-school.in", "https://demo-school.in", "03ABCDE1234F1Z5",
            "Asia/Kolkata", "hi");
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.PutAsJsonAsync("/api/v1/school", update, J)).StatusCode);

        var saved = await Read<SchoolProfile>(await admin.PutAsJsonAsync("/api/v1/school", update, J));
        Assert.Equal("hi", saved.DefaultLanguage);
        Assert.Equal("03ABCDE1234F1Z5", saved.Gstin);

        var bad = await admin.PutAsJsonAsync("/api/v1/school", update with { PostalCode = "12345", TimeZone = "Mars/Base" }, J);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var body = await bad.Content.ReadAsStringAsync();
        Assert.Contains("postalCode", body);
        Assert.Contains("timeZone", body);
    }

    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private static MultipartFormDataContent Upload(byte[] bytes, string name, string type)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        return new MultipartFormDataContent { { content, "file", name } };
    }

    [Fact]
    public async Task Logo_upload_checks_real_file_type_and_is_downloadable_only_within_the_school()
    {
        var admin = await Admin();

        var fake = await admin.PostAsync("/api/v1/school/logo", Upload("<script>alert(1)</script>"u8.ToArray(), "logo.png", "image/png"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, fake.StatusCode);

        var ok = await admin.PostAsync("/api/v1/school/logo", Upload(TinyPng, "../../etc/logo.png", "application/octet-stream"));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var profile = await Read<SchoolProfile>(ok);
        Assert.NotNull(profile.LogoFileId);

        var teacher = await Teacher();
        var download = await teacher.GetAsync($"/api/v1/files/{profile.LogoFileId}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("image/png", download.Content.Headers.ContentType!.MediaType);
        Assert.Equal(TinyPng, await download.Content.ReadAsByteArrayAsync());

        // Another school cannot fetch it even with the id.
        var sa = await api.ClientForAsync(null, ApiFactory.SuperAdminEmail, ApiFactory.SuperAdminPassword);
        await sa.PostAsJsonAsync("/api/v1/schools", new CreateSchoolRequest("OTHER1", "Other School", Board.StateBoard, "Road 1", null,
            "Patiala", "Punjab", "147001", "+91175000000", "o@other.in", null, "Other Admin", "admin@other.in", null, "Other@2026"), J);
        var other = await api.ClientForAsync("OTHER1", "admin@other.in", "Other@2026");
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/v1/files/{profile.LogoFileId}")).StatusCode);

        // New school got a board-appropriate default grading scale and sees none of DEMO's classes.
        var grading = await other.GetFromJsonAsync<List<GradeConfigItem>>("/api/v1/grading", J);
        Assert.Equal("State board divisions", Assert.Single(grading!).Name);
        Assert.Empty((await other.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!);
    }

    // ---------------- Classes, sections, subjects ----------------

    [Fact]
    public async Task Classes_and_sections_follow_uniqueness_and_deletion_rules()
    {
        var admin = await Admin();
        var teacher = await Teacher();
        var session = await CurrentSession(admin);

        var classes = await teacher.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J);   // teachers may read
        Assert.Equal(15, classes!.Count);
        Assert.Equal("Nursery", classes[0].Name);
        Assert.Equal(["A", "B"], classes.Single(c => c.Name == "Class 6").Sections.Select(s => s.Name));
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.PostAsJsonAsync("/api/v1/classes", new SaveClassRequest("X", 1, null), J)).StatusCode);

        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/classes", new SaveClassRequest("class 6", 9, null), J)).StatusCode);

        var created = await Read<ClassItem>(await admin.PostAsJsonAsync("/api/v1/classes", new SaveClassRequest("Pre-Nursery", 0, null), J));
        var sec = await admin.PostAsJsonAsync("/api/v1/sections", new SaveSectionRequest(created.Id, session.Id, " a ", 20, null, "G1"), J);
        Assert.Equal(HttpStatusCode.Created, sec.StatusCode);
        var section = await Read<SectionItem>(sec);
        Assert.Equal("A", section.Name);                    // trimmed and upper-cased
        Assert.Equal(HttpStatusCode.Conflict,
            (await admin.PostAsJsonAsync("/api/v1/sections", new SaveSectionRequest(created.Id, session.Id, "A", 20, null, null), J)).StatusCode);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"/api/v1/classes/{created.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/sections/{section.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/classes/{created.Id}")).StatusCode);

        var invalid = await admin.PostAsJsonAsync("/api/v1/sections", new SaveSectionRequest(classes[5].Id, session.Id, "", 0, null, null), J);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task Class_subjects_can_be_replaced_and_subject_rules_hold()
    {
        var admin = await Admin();
        var session = await CurrentSession(admin);
        var class6 = (await admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!.Single(c => c.Name == "Class 7");
        var subjects = (await admin.GetFromJsonAsync<List<SubjectItem>>("/api/v1/subjects", J))!;
        var before = await admin.GetFromJsonAsync<List<ClassSubjectItem>>($"/api/v1/classes/{class6.Id}/subjects?sessionId={session.Id}", J);
        Assert.Equal(7, before!.Count);    // Class 7 seed: ENG, HIN, MATH, SCI, SST, COMP, PUN
        // Subjects with teachers can't be removed from a class; release Class 7's teachers first (the Phase 11 seed assigns them).
        foreach (var a in (await admin.GetFromJsonAsync<List<SchoolERP.Application.People.AssignmentItem>>($"/api/v1/teacher-assignments?sessionId={session.Id}", J))!.Where(a => a.ClassName == "Class 7"))
            Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/teacher-assignments/{a.Id}")).StatusCode);

        var sci = await Read<SubjectItem>(await admin.PostAsJsonAsync("/api/v1/subjects", new SaveSubjectRequest("gk", "General Knowledge", false, true), J));
        Assert.Equal("GK", sci.Code);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/subjects", new SaveSubjectRequest("GK", "Other", false, false), J)).StatusCode);

        var wanted = new List<ClassSubjectEntry>
        {
            new(subjects.Single(s => s.Code == "ENG").Id, 7), new(subjects.Single(s => s.Code == "MATH").Id, 7), new(sci.Id, 1)
        };
        var set = await admin.PutAsJsonAsync($"/api/v1/classes/{class6.Id}/subjects", new SetClassSubjectsRequest(session.Id, wanted), J);
        var after = await Read<List<ClassSubjectItem>>(set);
        Assert.Equal(["English", "General Knowledge", "Mathematics"], after.Select(s => s.SubjectName));
        Assert.Equal(7, after.Single(s => s.SubjectCode == "ENG").PeriodsPerWeek);

        var dupes = await admin.PutAsJsonAsync($"/api/v1/classes/{class6.Id}/subjects",
            new SetClassSubjectsRequest(session.Id, [wanted[0], wanted[0]]), J);
        Assert.Equal(HttpStatusCode.BadRequest, dupes.StatusCode);

        // A subject in use can't be deleted; an unused one can.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"/api/v1/subjects/{sci.Id}")).StatusCode);
        var unused = await Read<SubjectItem>(await admin.PostAsJsonAsync("/api/v1/subjects", new SaveSubjectRequest("ART", "Art", false, true), J));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/subjects/{unused.Id}")).StatusCode);
    }

    // ---------------- Calendar & holidays ----------------

    [Fact]
    public async Task Holidays_stay_inside_their_session_and_calendar_counts_working_days()
    {
        var admin = await Admin();
        var session = await CurrentSession(admin);

        var outside = await admin.PostAsJsonAsync("/api/v1/calendar/holidays", new SaveHolidayRequest(session.Id, "Too late", new(2027, 4, 5), new(2027, 4, 5)), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, outside.StatusCode);
        var overlap = await admin.PostAsJsonAsync("/api/v1/calendar/holidays", new SaveHolidayRequest(session.Id, "Clash", new(2026, 6, 15), new(2026, 7, 2)), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overlap.StatusCode);
        Assert.Contains("Summer Vacation", await overlap.Content.ReadAsStringAsync());

        // Week of 10–16 Aug 2026: Mon–Sat working by default, Sat 15 Aug is Independence Day → 5 working days.
        var teacher = await Teacher();
        var week = await teacher.GetFromJsonAsync<CalendarView>("/api/v1/calendar?from=2026-08-10&to=2026-08-16", J);
        Assert.Equal(5, week!.WorkingDays);
        Assert.Contains(week.Entries, e => e.Kind == "holiday" && e.Title == "Independence Day");

        // Events show on their school-local date (Sports Day 12 Dec 09:00 IST).
        var dec = await teacher.GetFromJsonAsync<CalendarView>("/api/v1/calendar?from=2026-12-01&to=2026-12-31", J);
        var sports = dec!.Entries.Single(e => e.Title == "Annual Sports Day");
        Assert.Equal(new DateOnly(2026, 12, 12), sports.From);

        var created = await admin.PostAsJsonAsync("/api/v1/calendar/holidays", new SaveHolidayRequest(session.Id, "Lohri", new(2027, 1, 13), new(2027, 1, 13)), J);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await teacher.PostAsJsonAsync("/api/v1/calendar/holidays", new SaveHolidayRequest(session.Id, "No", new(2027, 1, 14), new(2027, 1, 14)), J)).StatusCode);
    }

    [Fact]
    public async Task Timings_are_validated_and_saved()
    {
        var admin = await Admin();
        var defaults = await admin.GetFromJsonAsync<SchoolTimings>("/api/v1/school/timings", J);
        Assert.Equal(new TimeOnly(8, 0), defaults!.StartTime);

        var bad = defaults with { HalfDays = [DayOfWeek.Sunday] };
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/v1/school/timings", bad, J)).StatusCode);

        var good = defaults with { StartTime = new(7, 50), EndTime = new(13, 50), HalfDays = [DayOfWeek.Saturday], HalfDayEndTime = new(11, 30) };
        var saved = await Read<SchoolTimings>(await admin.PutAsJsonAsync("/api/v1/school/timings", good, J));
        Assert.Equal(new TimeOnly(7, 50), saved.StartTime);
        Assert.Equal([DayOfWeek.Saturday], saved.HalfDays);
    }

    // ---------------- Grading ----------------

    [Fact]
    public async Task Grading_scales_validate_bands_and_protect_the_default()
    {
        var admin = await Admin();
        var scales = (await admin.GetFromJsonAsync<List<GradeConfigItem>>("/api/v1/grading", J))!;
        var cbse = Assert.Single(scales);
        Assert.True(cbse.IsDefault);
        Assert.Equal("A1", (await admin.GetFromJsonAsync<GradeResult>($"/api/v1/grading/{cbse.Id}/preview?percent=92", J))!.Grade);

        var noZero = new SaveGradeConfigRequest("Bad", Board.Other, false, [new(50, "P", null, null), new(80, "D", null, null)]);
        var res = await admin.PostAsJsonAsync("/api/v1/grading", noZero, J);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Contains("start at 0%", await res.Content.ReadAsStringAsync());

        var preset = await Read<GradeConfigItem>(await admin.PostAsync("/api/v1/grading/from-preset/primary-descriptive", null));
        Assert.False(preset.IsDefault);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"/api/v1/grading/{cbse.Id}")).StatusCode);

        // Make the new one default; the old one is no longer default and can then be deleted.
        var promoted = await admin.PutAsJsonAsync($"/api/v1/grading/{preset.Id}",
            new SaveGradeConfigRequest(preset.Name, preset.Board, true, preset.Bands), J);
        Assert.True((await Read<GradeConfigItem>(promoted)).IsDefault);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/grading/{cbse.Id}")).StatusCode);
    }

    [Fact]
    public async Task Overview_reports_real_counts()
    {
        var admin = await Admin();
        var o = await admin.GetFromJsonAsync<SchoolOverview>("/api/v1/school/overview", J);
        Assert.Equal("2026-27", o!.CurrentSession);
        Assert.True(o.Classes >= 15);
        Assert.True(o.SectionsThisSession >= 27);
        Assert.True(o.Subjects >= 14);
        Assert.Equal(1, o.Branches);
        Assert.True(o.HasGrading);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await Teacher()).GetAsync("/api/v1/school/overview")).StatusCode);
    }
}

/// <summary>Session lifecycle mutates "current", so it gets its own database.</summary>
public class SessionLifecycleTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    [Fact]
    public async Task New_year_setup_overlap_rules_current_switch_lock_and_copy()
    {
        var admin = await api.ClientForAsync("DEMO", "admin@demo-school.in");
        var sessions = (await admin.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!;
        var current = sessions.Single(s => s.IsCurrent);
        var old = sessions.Single(s => s.Name == "2025-26");
        Assert.True(old.IsLocked);
        Assert.Equal(27, current.Sections);

        var overlap = await admin.PostAsJsonAsync("/api/v1/academic-sessions", new SaveAcademicSessionRequest("2026-27b", new(2027, 3, 1), new(2028, 2, 28)), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, overlap.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/v1/academic-sessions", new SaveAcademicSessionRequest("X", new(2028, 4, 1), new(2028, 3, 1)), J)).StatusCode);

        var next = (await admin.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!.FirstOrDefault(s => s.Name == "2027-28")
            ?? await (await admin.PostAsJsonAsync("/api/v1/academic-sessions",
            new SaveAcademicSessionRequest("2027-28", new(2027, 4, 1), new(2028, 3, 31)), J)).Content.ReadFromJsonAsync<AcademicSessionItem>(J);
        Assert.False(next!.IsCurrent);

        // Locked session is read-only.
        var class6 = (await admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!.Single(c => c.Name == "Class 6");
        var intoLocked = await admin.PostAsJsonAsync("/api/v1/sections", new SaveSectionRequest(class6.Id, old.Id, "C", 30, null, null), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, intoLocked.StatusCode);
        Assert.Contains("locked", await intoLocked.Content.ReadAsStringAsync());

        // Copy last year's structure into the new session; a second copy only skips. (The demo data already set 2027-28 up
        // this way for admissions, so there the first copy finds everything in place.)
        var copy = await (await admin.PostAsJsonAsync($"/api/v1/academic-sessions/{next.Id}/copy-structure",
            new CopyStructureRequest(current.Id, true, true), J)).Content.ReadFromJsonAsync<CopyStructureResult>(J);
        Assert.Equal(27, next.Sections + copy!.SectionsCreated);
        Assert.True(next.Sections > 0 || copy.ClassSubjectsCreated > 80);
        Assert.True((await admin.GetFromJsonAsync<List<ClassItem>>($"/api/v1/classes?sessionId={next.Id}", J))!.Sum(c => c.Sections.Count) == 27);
        var again = await (await admin.PostAsJsonAsync($"/api/v1/academic-sessions/{next.Id}/copy-structure",
            new CopyStructureRequest(current.Id, true, true), J)).Content.ReadFromJsonAsync<CopyStructureResult>(J);
        Assert.Equal(0, again!.SectionsCreated + again.ClassSubjectsCreated);

        // Current session can't be locked or deleted; switching current works and keeps exactly one current.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync($"/api/v1/academic-sessions/{current.Id}/lock", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/v1/academic-sessions/{next.Id}/set-current", null)).StatusCode);
        var after = (await admin.GetFromJsonAsync<List<AcademicSessionItem>>("/api/v1/academic-sessions", J))!;
        Assert.Equal("2027-28", Assert.Single(after, s => s.IsCurrent).Name);
        Assert.Equal(27, (await admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!.Sum(c => c.Sections.Count));

        Assert.Equal(HttpStatusCode.OK, (await admin.PostAsync($"/api/v1/academic-sessions/{current.Id}/lock", null)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"/api/v1/academic-sessions/{next.Id}")).StatusCode);
    }
}
