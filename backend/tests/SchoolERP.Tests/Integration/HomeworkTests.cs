using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Learning;
using SchoolERP.Application.Mobile;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 7: homework set by the subject teacher for own sections, attachments, student/parent submission with files,
/// late rules, return and resubmit, evaluation within max marks, notebook checks, edit/delete rules, reports, study material.
/// Demo: Demo Teacher teaches Maths in 6 A and 6 B; demo Student = Aarav (6 A); demo Parent = Aarav + Diya (2 A).
/// </summary>
public class HomeworkTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAEAAAABACAIAAAAlC+aJAAAAQ0lEQVR42u3OMQ0AAAgDsM2/aDDBQUgV1JPUtGrz1gAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADgbQEbAAH39GDDAAAAAElFTkSuQmCC");
    private static readonly byte[] Pdf = "%PDF-1.4\n1 0 obj<<>>endobj\ntrailer<<>>\n%%EOF\n"u8.ToArray();

    private sealed record Ctx(HttpClient Teacher, HttpClient Student, HttpClient Parent, HttpClient Admin, Guid Math, Guid Sci, Guid SixA, Guid SixB, Guid TenA, Guid Aarav, Guid Diya, Guid TeacherId);

    private async Task<Ctx> SetupAsync()
    {
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var parent = await api.ClientForAsync(Demo, "parent@demo-school.in");
        var subjects = (await admin.GetFromJsonAsync<List<SubjectItem>>("/api/v1/subjects", J))!;
        var dash = (await teacher.GetFromJsonAsync<TeacherDashboard>("/api/v1/me/teacher-dashboard", J))!;
        var tenA = (await admin.GetFromJsonAsync<SchoolERP.Application.Attendance.SectionsForDate>("/api/v1/attendance/sections", J))!.Sections.Single(s => s.ClassName == "Class 10" && s.SectionName == "A").SectionId;
        var children = (await parent.GetFromJsonAsync<List<ChildSummary>>("/api/v1/me/children", J))!;
        return new Ctx(teacher, await api.ClientForAsync(Demo, "student@demo-school.in"), parent, admin,
            subjects.Single(s => s.Code == "MATH").Id, subjects.Single(s => s.Code == "SCI").Id,
            dash.Sections.Single(s => s.SectionName == "A").SectionId, dash.Sections.Single(s => s.SectionName == "B").SectionId, tenA,
            children.Single(c => c.FullName.StartsWith("Aarav")).StudentId, children.Single(c => c.FullName.StartsWith("Diya")).StudentId, dash.TeacherId);
    }

    private static SaveHomeworkRequest Hw(Guid subject, IReadOnlyList<Guid> sections, string title = "Practice set", bool submit = true, decimal? max = 10, bool late = true) =>
        new(title, "Do questions 1 to 10.", subject, sections, DateTime.UtcNow.AddDays(2), submit, late, submit ? max : null, null);

    private static async Task<HomeworkDetail> CreateAsync(HttpClient c, SaveHomeworkRequest req)
    {
        var res = await c.PostAsJsonAsync("/api/v1/homework", req, J);
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        return (await res.Content.ReadFromJsonAsync<HomeworkDetail>(J))!;
    }

    private static MultipartFormDataContent FileForm(byte[] bytes, string name, string type, Guid? studentId = null)
    {
        var form = new MultipartFormDataContent();
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(type);
        form.Add(content, "file", name);
        if (studentId is not null) form.Add(new StringContent(studentId.ToString()!), "studentId");
        return form;
    }

    private async Task MoveDueAsync(Guid homeworkId, DateTime due)
    {
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var h = await db.Homework.IgnoreQueryFilters().SingleAsync(x => x.Id == homeworkId);
        h.DueAt = due;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Teacher_sets_homework_for_own_sections_with_attachments_and_notices()
    {
        var c = await SetupAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsJsonAsync("/api/v1/homework", Hw(c.Sci, [c.SixA]), J)).StatusCode);   // not their subject
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsJsonAsync("/api/v1/homework", Hw(c.Math, [c.TenA]), J)).StatusCode);  // not their section
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsJsonAsync("/api/v1/homework", Hw(c.Math, [c.SixA]) with { DueAt = DateTime.UtcNow.AddHours(-1) }, J)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Student.PostAsJsonAsync("/api/v1/homework", Hw(c.Math, [c.SixA]), J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Admin.PostAsJsonAsync("/api/v1/homework", Hw(c.Math, [c.SixA]), J)).StatusCode);   // office must name the teacher

        var h = await CreateAsync(c.Teacher, Hw(c.Math, [c.SixA, c.SixB], "Ratio and proportion"));
        Assert.Equal(["Class 6 A", "Class 6 B"], h.Sections.Select(s => s.Label));
        Assert.True(h.CanEdit);
        Assert.Equal(34, h.Stats!.Students);

        var files = (await (await c.Teacher.PostAsync($"/api/v1/homework/{h.Id}/attachments", FileForm(Pdf, "worksheet.pdf", "application/pdf"))).Content.ReadFromJsonAsync<List<FileRef>>(J))!;
        Assert.Equal("worksheet.pdf", Assert.Single(files).FileName);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsync($"/api/v1/homework/{h.Id}/attachments", FileForm("hello"u8.ToArray(), "notes.txt", "text/plain"))).StatusCode);

        // Students and parents of 6 A see it and can open the attachment; Diya (2 A) doesn't get it.
        var mine = (await c.Student.GetFromJsonAsync<PagedResult<HomeworkListItem>>("/api/v1/homework/student?filter=pending", J))!;
        var item = mine.Items.Single(i => i.Id == h.Id);
        Assert.Equal((SubmissionStatus.Pending, 1, "Demo Teacher"), (item.Mine!.Status, item.AttachmentCount, item.TeacherName));
        Assert.Equal(HttpStatusCode.OK, (await c.Student.GetAsync($"/api/v1/files/{files[0].Id}")).StatusCode);
        var diya = (await c.Parent.GetFromJsonAsync<PagedResult<HomeworkListItem>>($"/api/v1/homework/student?studentId={c.Diya}", J))!;
        Assert.DoesNotContain(diya.Items, i => i.Id == h.Id);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Parent.GetAsync($"/api/v1/homework/{h.Id}?studentId={c.Diya}")).StatusCode);

        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var parentUser = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == "parent@demo-school.in");
        Assert.True(await db.Notifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == parentUser.Id && n.Type == "HOMEWORK_NEW" && n.DataJson!.Contains(h.Id.ToString())));
    }

    [Fact]
    public async Task Student_submits_teacher_returns_student_resubmits_and_teacher_evaluates()
    {
        var c = await SetupAsync();
        var h = await CreateAsync(c.Teacher, Hw(c.Math, [c.SixA], "Integers practice"));
        var url = $"/api/v1/homework/{h.Id}";

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Student.PostAsJsonAsync($"{url}/submission", new SubmitRequest(c.Aarav, " "), J)).StatusCode);
        var withFile = (await (await c.Student.PostAsync($"{url}/submission/files", FileForm(Png, "page1.png", "image/png", c.Aarav))).Content.ReadFromJsonAsync<SubmissionView>(J))!;
        Assert.Equal((SubmissionStatus.Pending, 1), (withFile.Status, withFile.Files.Count));
        var sub = (await (await c.Student.PostAsJsonAsync($"{url}/submission", new SubmitRequest(c.Aarav, "My answers are in the photo."), J)).Content.ReadFromJsonAsync<SubmissionView>(J))!;
        Assert.Equal((SubmissionStatus.Submitted, false, 1), (sub.Status, sub.IsLate, sub.Attempts));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Teacher.PostAsJsonAsync($"{url}/submission", new SubmitRequest(c.Aarav, "x"), J)).StatusCode);

        // Parent and teacher can open the answer file.
        Assert.Equal(HttpStatusCode.OK, (await c.Parent.GetAsync($"/api/v1/files/{withFile.Files[0].Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Teacher.GetAsync($"/api/v1/files/{withFile.Files[0].Id}")).StatusCode);

        // Return needs feedback; student resubmits.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Teacher.PostAsJsonAsync($"{url}/evaluate", new EvaluateRequest(c.Aarav, EvaluationAction.Return, null, null), J)).StatusCode);
        var returned = (await (await c.Teacher.PostAsJsonAsync($"{url}/evaluate", new EvaluateRequest(c.Aarav, EvaluationAction.Return, null, "Q4 is missing."), J)).Content.ReadFromJsonAsync<SubmissionView>(J))!;
        Assert.Equal((SubmissionStatus.Returned, "Q4 is missing."), (returned.Status, returned.Feedback));
        var again = (await (await c.Parent.PostAsJsonAsync($"{url}/submission", new SubmitRequest(c.Aarav, "Added Q4."), J)).Content.ReadFromJsonAsync<SubmissionView>(J))!;
        Assert.Equal((SubmissionStatus.Submitted, 2, "Demo Parent"), (again.Status, again.Attempts, again.SubmittedByName));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsJsonAsync($"{url}/evaluate", new EvaluateRequest(c.Aarav, EvaluationAction.Evaluate, 12, null), J)).StatusCode);
        var done = (await (await c.Teacher.PostAsJsonAsync($"{url}/evaluate", new EvaluateRequest(c.Aarav, EvaluationAction.Evaluate, 8, "Good"), J)).Content.ReadFromJsonAsync<SubmissionView>(J))!;
        Assert.Equal((SubmissionStatus.Evaluated, 8m, "Demo Teacher"), (done.Status, done.Score!.Value, done.EvaluatedBy));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Student.PostAsJsonAsync($"{url}/submission", new SubmitRequest(c.Aarav, "change"), J)).StatusCode);

        var list = (await c.Parent.GetFromJsonAsync<PagedResult<HomeworkListItem>>($"/api/v1/homework/student?studentId={c.Aarav}&filter=evaluated", J))!;
        Assert.Equal(8m, list.Items.Single(i => i.Id == h.Id).Mine!.Score);
        var all = (await c.Teacher.GetFromJsonAsync<List<SubmissionView>>($"{url}/submissions", J))!;
        Assert.Equal(18, all.Count);
        Assert.Equal(1, all.Count(s => s.Status == SubmissionStatus.Evaluated));

        // A student can't submit for someone else.
        var other = all.First(s => s.StudentId != c.Aarav).StudentId;
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Student.PostAsJsonAsync($"{url}/submission", new SubmitRequest(other, "x"), J)).StatusCode);
    }

    [Fact]
    public async Task Late_work_is_marked_late_or_refused_and_overdue_shows_in_the_list()
    {
        var c = await SetupAsync();
        var lateOk = await CreateAsync(c.Teacher, Hw(c.Math, [c.SixA], "Late allowed", late: true));
        var lateNo = await CreateAsync(c.Teacher, Hw(c.Math, [c.SixA], "Late not allowed", late: false));
        await MoveDueAsync(lateOk.Id, DateTime.UtcNow.AddHours(-3));
        await MoveDueAsync(lateNo.Id, DateTime.UtcNow.AddHours(-3));

        var overdue = (await c.Student.GetFromJsonAsync<PagedResult<HomeworkListItem>>("/api/v1/homework/student?filter=overdue", J))!;
        Assert.Contains(overdue.Items, i => i.Id == lateOk.Id && i.IsOverdue);
        var s = (await (await c.Student.PostAsJsonAsync($"/api/v1/homework/{lateOk.Id}/submission", new SubmitRequest(c.Aarav, "Sorry, late."), J)).Content.ReadFromJsonAsync<SubmissionView>(J))!;
        Assert.Equal((SubmissionStatus.Late, true), (s.Status, s.IsLate));
        var refused = await c.Student.PostAsJsonAsync($"/api/v1/homework/{lateNo.Id}/submission", new SubmitRequest(c.Aarav, "Late"), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Contains("late work", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Notebook_homework_is_checked_in_class_not_submitted()
    {
        var c = await SetupAsync();
        var h = await CreateAsync(c.Teacher, Hw(c.Math, [c.SixA], "Learn formulas", submit: false));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Student.PostAsJsonAsync($"/api/v1/homework/{h.Id}/submission", new SubmitRequest(c.Aarav, "done"), J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsJsonAsync($"/api/v1/homework/{h.Id}/evaluate", new EvaluateRequest(c.Aarav, EvaluationAction.Evaluate, null, null), J)).StatusCode);
        var roster = (await c.Teacher.GetFromJsonAsync<List<SubmissionView>>($"/api/v1/homework/{h.Id}/submissions", J))!;
        var done = roster.Take(16).Select(r => r.StudentId).ToList();
        var checkedList = (await (await c.Teacher.PostAsJsonAsync($"/api/v1/homework/{h.Id}/notebook-check", new NotebookCheckRequest(c.SixA, done, null), J))
            .Content.ReadFromJsonAsync<List<SubmissionView>>(J))!;
        Assert.Equal(16, checkedList.Count(r => r.Status == SubmissionStatus.Evaluated));
        Assert.Equal(2, checkedList.Count(r => r.Status == SubmissionStatus.Returned && r.Feedback == "Not done"));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Teacher.PostAsJsonAsync($"/api/v1/homework/{h.Id}/notebook-check", new NotebookCheckRequest(c.SixB, done, null), J)).StatusCode);
    }

    [Fact]
    public async Task Edit_and_delete_protect_submitted_work_and_office_can_set_for_a_teacher()
    {
        var c = await SetupAsync();
        var h = await CreateAsync(c.Teacher, Hw(c.Math, [c.SixA, c.SixB], "Mensuration"));
        (await c.Student.PostAsJsonAsync($"/api/v1/homework/{h.Id}/submission", new SubmitRequest(c.Aarav, "answers"), J)).EnsureSuccessStatusCode();

        var dropSixA = Hw(c.Math, [c.SixB], "Mensuration");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PutAsJsonAsync($"/api/v1/homework/{h.Id}", dropSixA, J)).StatusCode);
        var edited = (await (await c.Teacher.PutAsJsonAsync($"/api/v1/homework/{h.Id}", Hw(c.Math, [c.SixA], "Mensuration (updated)"), J)).Content.ReadFromJsonAsync<HomeworkDetail>(J))!;
        Assert.Equal(("Mensuration (updated)", 1), (edited.Title, edited.Sections.Count));          // 6 B had no work, so it could go
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.DeleteAsync($"/api/v1/homework/{h.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Student.DeleteAsync($"/api/v1/homework/{h.Id}")).StatusCode);

        var byOffice = await CreateAsync(c.Admin, Hw(c.Math, [c.SixB], "Set by office") with { TeacherId = c.TeacherId });
        Assert.Equal("Demo Teacher", byOffice.TeacherName);
        Assert.Equal(HttpStatusCode.NoContent, (await c.Teacher.DeleteAsync($"/api/v1/homework/{byOffice.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Teacher.GetAsync($"/api/v1/homework/{byOffice.Id}")).StatusCode);
    }

    [Fact]
    public async Task Dashboards_reports_and_scope()
    {
        var c = await SetupAsync();
        var me = (await c.Student.GetFromJsonAsync<StudentDashboard>("/api/v1/me/student-dashboard", J))!;
        Assert.DoesNotContain(me.ComingSoon, m => m.Key == "homework");
        Assert.True(me.Homework!.Pending >= 2);                            // seeded: fractions worksheet + essay (+ notebook tables)
        var t = (await c.Teacher.GetFromJsonAsync<TeacherDashboard>("/api/v1/me/teacher-dashboard", J))!;
        Assert.True(t.SubmissionsToEvaluate > 0);

        var report = (await c.Teacher.GetFromJsonAsync<SectionHomeworkReport>($"/api/v1/homework/reports/section?sectionId={c.SixA}", J))!;
        Assert.True(report.HomeworkCount >= 1);
        Assert.Equal(18, report.Students.Count);
        Assert.All(report.Students, s => Assert.Equal(s.Assigned, s.OnTime + s.Late + s.Missing));
        Assert.Equal(HttpStatusCode.NotFound, (await c.Teacher.GetAsync($"/api/v1/homework/reports/section?sectionId={c.TenA}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Parent.GetAsync($"/api/v1/homework/reports/section?sectionId={c.SixA}")).StatusCode);
        var summary = (await c.Admin.GetFromJsonAsync<HomeworkSummaryReport>("/api/v1/homework/reports/summary", J))!;
        Assert.Contains(summary.Rows, r => r.ClassName == "Class 10" && r.SubjectName == "Science");
        var export = await c.Admin.GetAsync($"/api/v1/homework/reports/section/export?sectionId={c.TenA}");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);

        // Teachers list only homework they can see.
        var teacherList = (await c.Teacher.GetFromJsonAsync<PagedResult<HomeworkListItem>>("/api/v1/homework?pageSize=100", J))!;
        Assert.DoesNotContain(teacherList.Items, i => i.SubjectName == "Science");
        Assert.Contains((await c.Admin.GetFromJsonAsync<PagedResult<HomeworkListItem>>("/api/v1/homework?pageSize=100", J))!.Items, i => i.SubjectName == "Science");
    }

    [Fact]
    public async Task Study_material_by_subject_teachers()
    {
        var c = await SetupAsync();
        var classes = (await c.Admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!;
        var six = classes.Single(x => x.Name == "Class 6").Id;
        var ten = classes.Single(x => x.Name == "Class 10").Id;
        MultipartFormDataContent Form(Guid cls, Guid subject, string? link, byte[]? file = null)
        {
            var f = file is null ? new MultipartFormDataContent() : FileForm(file, "notes.pdf", "application/pdf");
            f.Add(new StringContent(cls.ToString()), "classId"); f.Add(new StringContent(subject.ToString()), "subjectId");
            f.Add(new StringContent("Notes"), "materialType"); f.Add(new StringContent("Decimals notes"), "title");
            if (link is not null) f.Add(new StringContent(link), "linkUrl");
            return f;
        }
        var res = await c.Teacher.PostAsync("/api/v1/materials", Form(six, c.Math, null, Pdf));
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        var item = (await res.Content.ReadFromJsonAsync<MaterialItem>(J))!;
        Assert.Equal("notes.pdf", item.File!.FileName);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Teacher.PostAsync("/api/v1/materials", Form(ten, c.Sci, "https://example.org/x"))).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsync("/api/v1/materials", Form(six, c.Math, null))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Teacher.PostAsync("/api/v1/materials", Form(six, c.Math, "http://insecure.example"))).StatusCode);

        var seen = (await c.Student.GetFromJsonAsync<List<MaterialItem>>("/api/v1/materials", J))!;
        Assert.Contains(seen, m => m.Id == item.Id);
        Assert.True(seen.Count >= 3);                                       // two seeded links + this file
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Student.DeleteAsync($"/api/v1/materials/{item.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await c.Teacher.DeleteAsync($"/api/v1/materials/{item.Id}")).StatusCode);
    }
}
