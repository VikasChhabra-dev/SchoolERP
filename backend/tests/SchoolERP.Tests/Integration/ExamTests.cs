using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Mobile;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Phase 8. Demo: Demo Teacher teaches Maths in 6 A/6 B and is class teacher of 6 A; the principal approves results.
/// Seed: Periodic Test 1 (Class 6 + 10, published), Half Yearly (Class 6, Maths 6 A submitted / 6 B draft), Periodic Test 2 (upcoming).
/// </summary>
public class ExamTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private async Task<(HttpClient Admin, HttpClient Principal, HttpClient Teacher, HttpClient Student, HttpClient Parent, Guid Six, Guid Ten, Guid Two, Guid Math, Guid Eng)> SetupAsync()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var classes = (await admin.GetFromJsonAsync<List<ClassItem>>("/api/v1/classes", J))!;
        var subjects = (await admin.GetFromJsonAsync<List<SubjectItem>>("/api/v1/subjects", J))!;
        return (admin, await api.ClientForAsync(Demo, "principal@demo-school.in"), await api.ClientForAsync(Demo, "teacher@demo-school.in"),
            await api.ClientForAsync(Demo, "student@demo-school.in"), await api.ClientForAsync(Demo, "parent@demo-school.in"),
            classes.Single(c => c.Name == "Class 6").Id, classes.Single(c => c.Name == "Class 10").Id, classes.Single(c => c.Name == "Class 2").Id,
            subjects.Single(s => s.Code == "MATH").Id, subjects.Single(s => s.Code == "ENG").Id);
    }

    private static SaveExamRequest NewExam(string name) => new(name, "Unit Test", new(2026, 11, 2), new(2026, 11, 21), 0, null, true, "Good effort.");

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(J))!;
    }

    private static SaveMarksRequest Fill(MarksSheetView s, decimal score, int absentAt = -1, int exemptAt = -1) =>
        new(s.Students.Select((r, i) => new MarkEntry(r.StudentId, i == absentAt || i == exemptAt ? null : score, null, i == absentAt, i == exemptAt, null)).ToList());

    [Fact]
    public async Task Exam_setup_rules()
    {
        var c = await SetupAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Teacher.PostAsJsonAsync("/api/v1/exams", NewExam("Teacher exam"), J)).StatusCode);
        var e = await Ok<ExamDetail>(c.Admin.PostAsJsonAsync("/api/v1/exams", NewExam("Unit Test Setup"), J));
        Assert.Equal(HttpStatusCode.Conflict, (await c.Admin.PostAsJsonAsync("/api/v1/exams", NewExam("Unit Test Setup"), J)).StatusCode);

        var paper = new SavePaperRequest(c.Six, c.Math, new(2026, 11, 2), new(9, 0), new(10, 0), 25, 0, 9);
        e = await Ok<ExamDetail>(c.Admin.PostAsJsonAsync($"/api/v1/exams/{e.Id}/papers", paper, J));
        Assert.Single(e.Papers);
        Assert.Equal(HttpStatusCode.Conflict, (await c.Admin.PostAsJsonAsync($"/api/v1/exams/{e.Id}/papers", paper, J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Admin.PostAsJsonAsync($"/api/v1/exams/{e.Id}/papers", paper with { ExamDate = new(2026, 12, 10) }, J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Admin.PostAsJsonAsync($"/api/v1/exams/{e.Id}/papers", paper with { SubjectId = c.Eng, StartTime = new(9, 30), EndTime = new(10, 30) }, J)).StatusCode); // clash
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Admin.PostAsJsonAsync($"/api/v1/exams/{e.Id}/papers", paper with { SubjectId = c.Eng, PassingMarks = 30 }, J)).StatusCode);

        e = await Ok<ExamDetail>(c.Admin.PostAsJsonAsync($"/api/v1/exams/{e.Id}/papers/class", new AddClassPapersRequest(c.Two, new(2026, 11, 2), new(9, 0), new(10, 0), 20, 0, 7), J));
        var twos = e.Papers.Where(p => p.ClassName == "Class 2").ToList();
        Assert.True(twos.Count >= 3);
        Assert.Equal(twos.Count, twos.Select(p => p.ExamDate).Distinct().Count());     // one per day
        Assert.False(e.CanPublish);
        Assert.Contains(e.PublishBlockers, b => b.Contains("not approved"));
        Assert.Equal(HttpStatusCode.NoContent, (await c.Admin.DeleteAsync($"/api/v1/exams/{e.Id}")).StatusCode);
    }

    [Fact]
    public async Task Marks_entry_submit_approve_return_publish_and_unpublish()
    {
        var c = await SetupAsync();
        var e = await Ok<ExamDetail>(c.Admin.PostAsJsonAsync("/api/v1/exams", NewExam("Unit Test Flow"), J));
        e = await Ok<ExamDetail>(c.Admin.PostAsJsonAsync($"/api/v1/exams/{e.Id}/papers", new SavePaperRequest(c.Six, c.Math, new(2026, 11, 3), new(9, 0), new(10, 0), 25, 0, 9), J));
        var paperId = e.Papers.Single().Id;

        var mine = (await c.Teacher.GetFromJsonAsync<List<SheetListItem>>($"/api/v1/exams/sheets?examId={e.Id}", J))!;
        Assert.Equal(["A", "B"], mine.Select(x => x.SectionName));
        Assert.All(mine, x => Assert.True(x.CanEdit && !x.CanApprove));
        var (sixA, sixB) = (mine[0].SectionId, mine[1].SectionId);
        var url = $"/api/v1/exams/papers/{paperId}/sections/{sixA}";

        var sheet = await Ok<MarksSheetView>(c.Teacher.GetAsync(url));
        Assert.Equal((18, ResultStatus.Draft), (sheet.Students.Count, sheet.Status));
        sheet = await Ok<MarksSheetView>(c.Teacher.PutAsJsonAsync(url, new SaveMarksRequest([new MarkEntry(sheet.Students[0].StudentId, 20, null, false, false, null)]), J));  // partial draft
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PutAsJsonAsync(url, new SaveMarksRequest([new MarkEntry(sheet.Students[0].StudentId, 30, null, false, false, null)]), J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PostAsync($"{url}/submit", null)).StatusCode);   // blanks
        sheet = await Ok<MarksSheetView>(c.Teacher.PutAsJsonAsync(url, Fill(sheet, 18, absentAt: 3, exemptAt: 4), J));
        sheet = await Ok<MarksSheetView>(c.Teacher.PostAsync($"{url}/submit", null));
        Assert.Equal((ResultStatus.Submitted, false), (sheet.Status, sheet.CanEdit));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PutAsJsonAsync(url, Fill(sheet, 19), J)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Teacher.PostAsync($"{url}/approve", null)).StatusCode);

        // Return with a reason → back to the teacher, who is notified.
        sheet = await Ok<MarksSheetView>(c.Principal.PostAsJsonAsync($"{url}/return", new ReturnSheetRequest("Roll 6 marks look wrong."), J));
        Assert.Equal((ResultStatus.Draft, "Roll 6 marks look wrong."), (sheet.Status, sheet.ReturnReason));
        using (var scope = api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tu = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == "teacher@demo-school.in");
            Assert.True(await db.Notifications.IgnoreQueryFilters().AnyAsync(n => n.UserId == tu.Id && n.Type == "MARKS_RETURNED"));
        }
        sheet = await Ok<MarksSheetView>(c.Teacher.PutAsJsonAsync(url, Fill(sheet, 21, absentAt: 3, exemptAt: 4), J));
        await Ok<MarksSheetView>(c.Teacher.PostAsync($"{url}/submit", null));
        sheet = await Ok<MarksSheetView>(c.Principal.PostAsync($"{url}/approve", null));
        Assert.Equal((ResultStatus.Approved, "Demo Principal"), (sheet.Status, sheet.ApprovedByName));

        // Can't publish while 6 B is open.
        var blocked = await c.Principal.PostAsync($"/api/v1/exams/{e.Id}/publish", null);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, blocked.StatusCode);
        Assert.Contains("1 of 2", await blocked.Content.ReadAsStringAsync());
        var urlB = $"/api/v1/exams/papers/{paperId}/sections/{sixB}";
        var b = await Ok<MarksSheetView>(c.Teacher.GetAsync(urlB));
        await Ok<MarksSheetView>(c.Teacher.PutAsJsonAsync(urlB, new SaveMarksRequest(b.Students.Select((r, i) => new MarkEntry(r.StudentId, 5 + i, null, false, false, null)).ToList()), J));
        await Ok<MarksSheetView>(c.Teacher.PostAsync($"{urlB}/submit", null));
        await Ok<MarksSheetView>(c.Principal.PostAsync($"{urlB}/approve", null));
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Teacher.PostAsync($"/api/v1/exams/{e.Id}/publish", null)).StatusCode);
        e = await Ok<ExamDetail>(c.Principal.PostAsync($"/api/v1/exams/{e.Id}/publish", null));
        Assert.Equal(ResultStatus.Published, e.Status);

        // Student sees the result; marks and papers are frozen.
        var me = (await c.Student.GetFromJsonAsync<StudentExams>("/api/v1/exams/student", J))!;
        var r = me.Results.Single(x => x.ExamId == e.Id);
        Assert.Equal((84m, "A2", true), (r.Percentage, r.Grade, r.Passed));      // 21/25
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Principal.PutAsJsonAsync(url, Fill(sheet, 10), J)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Admin.PutAsJsonAsync($"/api/v1/exams/{e.Id}/papers/{paperId}", new SavePaperRequest(c.Six, c.Math, new(2026, 11, 3), new(9, 0), new(10, 0), 30, 0, 9), J)).StatusCode);

        var card = await Ok<ReportCardView>(c.Student.GetAsync($"/api/v1/exams/{e.Id}/report-cards/{me.StudentId}"));
        Assert.Equal((1, 34), (card.Subjects.Count, card.ClassSize));
        Assert.True(card.PresentDays > 0 && card.WorkingDays >= card.PresentDays);      // attendance up to the exam's end
        Assert.NotNull(card.ClassRank);
        var absentRow = (await Ok<ResultSheet>(c.Admin.GetAsync($"/api/v1/exams/{e.Id}/classes/{c.Six}/results"))).Students.First(x => x.SubjectMarks[0] == "AB");
        Assert.False(absentRow.Passed);

        // Unpublish needs a reason and hides results again.
        Assert.Equal(HttpStatusCode.BadRequest, (await c.Principal.PostAsJsonAsync($"/api/v1/exams/{e.Id}/unpublish", new UnpublishRequest(""), J)).StatusCode);
        e = await Ok<ExamDetail>(c.Principal.PostAsJsonAsync($"/api/v1/exams/{e.Id}/unpublish", new UnpublishRequest("Re-checking one paper"), J));
        Assert.NotEqual(ResultStatus.Published, e.Status);
        Assert.Equal(HttpStatusCode.NotFound, (await c.Student.GetAsync($"/api/v1/exams/{e.Id}/report-cards/{me.StudentId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await c.Principal.GetAsync($"/api/v1/exams/{e.Id}/report-cards/{me.StudentId}")).StatusCode);   // preview
    }

    [Fact]
    public async Task Report_cards_pdf_and_visibility()
    {
        var c = await SetupAsync();
        var exams = (await c.Admin.GetFromJsonAsync<List<ExamListItem>>("/api/v1/exams", J))!;
        var pt1 = exams.Single(x => x.Name == "Periodic Test 1");
        var hy = exams.Single(x => x.Name == "Half Yearly 2026");
        Assert.Equal(ResultStatus.Published, pt1.Status);
        Assert.Equal(["Class 6", "Class 10"], pt1.Classes);

        var children = (await c.Parent.GetFromJsonAsync<List<ChildSummary>>("/api/v1/me/children", J))!;
        var aarav = children.Single(x => x.FullName.StartsWith("Aarav")).StudentId;
        var diya = children.Single(x => x.FullName.StartsWith("Diya")).StudentId;
        var card = await Ok<ReportCardView>(c.Parent.GetAsync($"/api/v1/exams/{pt1.Id}/report-cards/{aarav}"));
        Assert.Equal(("Aarav Parent", "Class 6", "Demo Parent", "Demo Teacher"), (card.StudentName, card.ClassName, card.FatherName, card.ClassTeacherName));
        Assert.True(card.Subjects.Count >= 5 && card.TotalMax == card.Subjects.Where(s => !s.IsExempt).Sum(s => s.MaxMarks));
        Assert.Null(card.PresentDays);                                   // July: before the seeded attendance history
        Assert.NotEmpty(card.GradeScale);

        var pdf = await c.Parent.GetAsync($"/api/v1/exams/{pt1.Id}/report-cards/{aarav}/pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));

        Assert.Equal(HttpStatusCode.NotFound, (await c.Parent.GetAsync($"/api/v1/exams/{pt1.Id}/report-cards/{diya}")).StatusCode);   // Class 2 wasn't examined
        Assert.Equal(HttpStatusCode.NotFound, (await c.Student.GetAsync($"/api/v1/exams/{hy.Id}/report-cards/{aarav}")).StatusCode);   // not published
        var preview = await Ok<ReportCardView>(c.Principal.GetAsync($"/api/v1/exams/{hy.Id}/report-cards/{aarav}"));
        Assert.Null(preview.PublishedAt);
        var classmate = (await Ok<ResultSheet>(c.Admin.GetAsync($"/api/v1/exams/{pt1.Id}/classes/{c.Six}/results"))).Students.First(s => s.StudentId != aarav).StudentId;
        Assert.Equal(HttpStatusCode.NotFound, (await c.Student.GetAsync($"/api/v1/exams/{pt1.Id}/report-cards/{classmate}")).StatusCode);

        var me = (await c.Student.GetFromJsonAsync<StudentExams>("/api/v1/exams/student", J))!;
        Assert.Contains(me.Results, x => x.ExamId == pt1.Id);
        Assert.Contains(me.Upcoming, x => x.ExamName == "Periodic Test 2");
        Assert.NotNull(me.WeightedPercentage);
        var dash = (await c.Student.GetFromJsonAsync<StudentDashboard>("/api/v1/me/student-dashboard", J))!;
        Assert.DoesNotContain(dash.ComingSoon, m => m.Key == "exams");
        Assert.Equal("Periodic Test 1", dash.Exams!.LatestResult!.ExamName);
        Assert.NotEmpty(dash.Exams.NextPapers);
    }

    [Fact]
    public async Task Result_sheet_analysis_remarks_and_scope()
    {
        var c = await SetupAsync();
        var exams = (await c.Admin.GetFromJsonAsync<List<ExamListItem>>("/api/v1/exams", J))!;
        var pt1 = exams.Single(x => x.Name == "Periodic Test 1");
        var hy = exams.Single(x => x.Name == "Half Yearly 2026");

        var sheet = await Ok<ResultSheet>(c.Admin.GetAsync($"/api/v1/exams/{pt1.Id}/classes/{c.Six}/results"));
        Assert.Equal(34, sheet.Students.Count);
        var ranked = sheet.Students.Where(s => s.ClassRank != null).OrderBy(s => s.ClassRank).ToList();
        Assert.Equal(1, ranked[0].ClassRank);
        Assert.True(ranked.Zip(ranked.Skip(1)).All(p => p.First.Percentage >= p.Second.Percentage));
        Assert.Equal(HttpStatusCode.OK, (await c.Admin.GetAsync($"/api/v1/exams/{pt1.Id}/classes/{c.Six}/results/export")).StatusCode);

        var analysis = await Ok<ExamAnalysis>(c.Admin.GetAsync($"/api/v1/exams/{pt1.Id}/classes/{c.Ten}/analysis"));
        Assert.Equal(38, analysis.Students);
        Assert.InRange(analysis.Toppers.Count, 1, 5);
        Assert.All(analysis.Subjects, s => Assert.True(s.Appeared + s.Absent <= 38));

        Assert.Equal(HttpStatusCode.NotFound, (await c.Teacher.GetAsync($"/api/v1/exams/{pt1.Id}/classes/{c.Ten}/results")).StatusCode);   // doesn't teach Class 10
        Assert.Equal(34, (await Ok<ResultSheet>(c.Teacher.GetAsync($"/api/v1/exams/{pt1.Id}/classes/{c.Six}/results"))).Students.Count);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Parent.GetAsync($"/api/v1/exams/{pt1.Id}/classes/{c.Six}/results")).StatusCode);

        // Class teacher of 6 A writes remarks for Half Yearly; 6 B is not theirs; published exams are frozen.
        var sections = (await c.Teacher.GetFromJsonAsync<TeacherDashboard>("/api/v1/me/teacher-dashboard", J))!;
        var sixA = sections.Sections.Single(s => s.SectionName == "A").SectionId;
        var sixB = sections.Sections.Single(s => s.SectionName == "B").SectionId;
        Assert.True(sections.MarksSheetsToComplete > 0);                      // Half Yearly Maths 6 B is still a draft
        var remarks = await Ok<RemarksView>(c.Teacher.GetAsync($"/api/v1/exams/{hy.Id}/sections/{sixA}/remarks"));
        Assert.True(remarks.CanEdit);
        remarks = await Ok<RemarksView>(c.Teacher.PutAsJsonAsync($"/api/v1/exams/{hy.Id}/sections/{sixA}/remarks",
            new SaveRemarksRequest([new RemarkEntry(remarks.Students[0].StudentId, "Attentive and hardworking.")]), J));
        Assert.Equal("Attentive and hardworking.", remarks.Students[0].TeacherRemarks);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Teacher.GetAsync($"/api/v1/exams/{hy.Id}/sections/{sixB}/remarks")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Teacher.PutAsJsonAsync($"/api/v1/exams/{pt1.Id}/sections/{sixA}/remarks",
            new SaveRemarksRequest([new RemarkEntry(remarks.Students[0].StudentId, "x")]), J)).StatusCode);

        // Half Yearly: one sheet submitted waiting for the principal.
        var queue = (await c.Principal.GetFromJsonAsync<List<SheetListItem>>($"/api/v1/exams/sheets?examId={hy.Id}&status=Submitted", J))!;
        Assert.Contains(queue, q => q.SubjectName == "Mathematics" && q.SectionName == "A" && q.CanApprove);
    }
}
