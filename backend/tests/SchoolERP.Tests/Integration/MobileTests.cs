using System.Net;
using System.Net.Http.Json;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Common;
using SchoolERP.Application.Mobile;
using SchoolERP.Application.People;

namespace SchoolERP.Tests.Integration;

/// <summary>Phase 5 "me" endpoints used by the mobile apps. Seed: demo parent → Aarav (6 A) + Diya (2 A); demo student = Aarav.</summary>
public class MobileTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    [Fact]
    public async Task Parent_sees_both_children_and_can_switch_between_them_only()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var children = await parent.GetFromJsonAsync<List<ChildSummary>>("/api/v1/me/children", J);
        Assert.Equal(["Aarav Parent · Class 6 A", "Diya Parent · Class 2 A"], children!.Select(c => $"{c.FullName} · {c.ClassName} {c.SectionName}"));

        var first = await parent.GetFromJsonAsync<StudentDashboard>("/api/v1/me/student-dashboard", J);
        Assert.Equal("Aarav Parent", first!.FullName);
        var diya = await parent.GetFromJsonAsync<StudentDashboard>($"/api/v1/me/student-dashboard?studentId={children[1].StudentId}", J);
        Assert.Equal("Class 2", diya!.ClassName);

        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var stranger = (await admin.GetFromJsonAsync<PagedResult<StudentListItem>>("/api/v1/students?search=2026/0005", J))!.Items.Single();
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/api/v1/me/student-dashboard?studentId={stranger.Id}")).StatusCode);

        // Digital ID card: own child yes, others no.
        Assert.Equal(HttpStatusCode.OK, (await parent.GetAsync($"/api/v1/students/{children[0].StudentId}/id-card")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await parent.GetAsync($"/api/v1/students/{stranger.Id}/id-card")).StatusCode);
    }

    [Fact]
    public async Task Student_dashboard_has_real_class_subjects_teachers_and_calendar()
    {
        var student = await api.ClientForAsync(Demo, "student@demo-school.in");
        var d = await student.GetFromJsonAsync<StudentDashboard>("/api/v1/me/student-dashboard", J);
        Assert.Equal(("Aarav Parent", "Class 6", "A", 1), (d!.FullName, d.ClassName, d.SectionName, d.RollNumber ?? 0));
        Assert.Equal("Demo Teacher", d.ClassTeacherName);
        Assert.Equal(7, d.Subjects.Count);
        Assert.Equal("Demo Teacher", d.Subjects.Single(s => s.SubjectCode == "MATH").TeacherName);
        Assert.All(d.Subjects, s => Assert.NotNull(s.TeacherName));   // the demo school has a teacher for every subject (Phase 11 seed)
        Assert.Equal("2026-27", d.Session!.SessionName);
        Assert.True(d.Session.WorkingDaysTotal > 200 && d.Session.WorkingDaysSoFar <= d.Session.WorkingDaysTotal);
        Assert.Empty(d.ComingSoon);   // payments (10), timetable (11) and notices (12) have shipped
        Assert.DoesNotContain(d.ComingSoon, m => m.Key == "fees");
        Assert.NotNull(d.Fees);
        Assert.DoesNotContain(d.ComingSoon, m => m.Key == "exams");
        Assert.DoesNotContain(d.ComingSoon, m => m.Key == "homework");
        Assert.DoesNotContain(d.ComingSoon, m => m.Key == "attendance");

        // A student can't ask for someone else's dashboard.
        var other = (await (await api.ClientForAsync(Demo, "parent@demo-school.in")).GetFromJsonAsync<List<ChildSummary>>("/api/v1/me/children", J))!
            .Single(c => c.FullName.StartsWith("Diya"));
        Assert.Equal(HttpStatusCode.NotFound, (await student.GetAsync($"/api/v1/me/student-dashboard?studentId={other.StudentId}")).StatusCode);
    }

    [Fact]
    public async Task Teacher_dashboard_lists_sections_subjects_and_students()
    {
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var d = await teacher.GetFromJsonAsync<TeacherDashboard>("/api/v1/me/teacher-dashboard", J);
        Assert.Equal(["Class 6 A", "Class 6 B"], d!.Sections.Select(s => $"{s.ClassName} {s.SectionName}"));
        Assert.True(d.Sections[0].IsClassTeacher);
        Assert.All(d.Sections, s => Assert.Equal(["Mathematics"], s.Subjects));
        Assert.Equal(34, d.TotalStudents);
        Assert.Equal(12, d.PeriodsPerWeek);
        Assert.Equal("Class 6 A", d.ClassTeacherOf);

        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/api/v1/me/teacher-dashboard")).StatusCode);
    }

    [Fact]
    public async Task Device_tokens_and_language_preference_are_saved()
    {
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        Assert.Equal(HttpStatusCode.NoContent, (await parent.PostAsJsonAsync("/api/v1/me/devices", new RegisterDeviceRequest("fcm-token-abc", "android"), J)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PostAsJsonAsync("/api/v1/me/devices", new RegisterDeviceRequest("", "blackberry"), J)).StatusCode);

        // Same phone, next user: the token moves (no duplicate pushes to the previous user).
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.NoContent, (await teacher.PostAsJsonAsync("/api/v1/me/devices", new RegisterDeviceRequest("fcm-token-abc", "android"), J)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await teacher.DeleteAsync("/api/v1/me/devices?token=fcm-token-abc")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await parent.PutAsJsonAsync("/api/v1/me/preferences", new PreferencesRequest("hi"), J)).StatusCode);
        var me = await parent.GetFromJsonAsync<UserProfile>("/api/v1/auth/me", J);
        Assert.Equal("hi", me!.PreferredLanguage);
        Assert.Equal(HttpStatusCode.BadRequest, (await parent.PutAsJsonAsync("/api/v1/me/preferences", new PreferencesRequest("fr"), J)).StatusCode);
    }

    [Fact]
    public async Task Cors_allows_only_configured_origins()
    {
        var client = api.CreateClient();
        HttpRequestMessage Preflight(string origin)
        {
            var m = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/login");
            m.Headers.Add("Origin", origin);
            m.Headers.Add("Access-Control-Request-Method", "POST");
            m.Headers.Add("Access-Control-Request-Headers", "content-type");
            return m;
        }
        var ok = await client.SendAsync(Preflight("http://localhost:8081"));
        Assert.Equal("http://localhost:8081", ok.Headers.GetValues("Access-Control-Allow-Origin").Single());
        var evil = await client.SendAsync(Preflight("https://evil.example"));
        Assert.False(evil.Headers.Contains("Access-Control-Allow-Origin"));
    }
}
