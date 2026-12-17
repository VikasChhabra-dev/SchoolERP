using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Reports;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Jobs;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>Phase 15 reports and dashboard against the demo school.</summary>
public class ReportTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(J))!;
    }

    private async Task<T> InSchoolAsync<T>(Func<ScopeExtensions.SchoolScope, Task<T>> work)
    {
        Guid school;
        using (var scope = api.Services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            school = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Schools.IgnoreQueryFilters().Where(s => s.Code == Demo).Select(s => s.Id).FirstAsync();
        }
        using var s = api.Services.CreateScopeForSchool(school);
        return await work(s);
    }

    private static decimal Num(object? v) => v switch { System.Text.Json.JsonElement e when e.ValueKind == System.Text.Json.JsonValueKind.Number => e.GetDecimal(), _ => 0 };

    [Fact]
    public async Task Catalogue_follows_permissions()
    {
        var admin = await Ok<ReportCatalog>((await api.ClientForAsync(Demo, "admin@demo-school.in")).GetAsync("/api/v1/reports"));
        Assert.Equal(22, admin.Reports.Count);
        Assert.Equal(admin.Reports.Count, admin.Reports.Select(r => r.Key).Distinct().Count());
        Assert.NotEmpty(admin.ModuleReports);

        var accounts = await Ok<ReportCatalog>((await api.ClientForAsync(Demo, "accounts@demo-school.in")).GetAsync("/api/v1/reports"));
        Assert.Contains(accounts.Reports, r => r.Key == "fees-monthly");
        Assert.Contains(accounts.Reports, r => r.Key == "payroll-register");
        Assert.DoesNotContain(accounts.Reports, r => r.Category is "Examinations" or "Attendance" or "Admissions");
        var library = await Ok<ReportCatalog>((await api.ClientForAsync(Demo, "library@demo-school.in")).GetAsync("/api/v1/reports"));
        Assert.Contains(library.Reports, r => r.Key == "library-usage");
        Assert.DoesNotContain(library.Reports, r => r.Category == "Fees & finance");

        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/v1/reports")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/v1/reports/students-strength")).StatusCode);
        var acc = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await acc.GetAsync("/api/v1/reports/exam-classes")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await acc.GetAsync("/api/v1/reports/no-such-report")).StatusCode);
    }

    [Fact]
    public async Task Every_report_runs_and_rows_match_columns()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var cat = await Ok<ReportCatalog>(admin.GetAsync("/api/v1/reports"));
        var opts = await Ok<ReportOptions>(admin.GetAsync("/api/v1/reports/options"));
        var exam = opts.Exams.First(e => e.Published);
        var six = opts.Classes.Single(c => c.Name == "Class 6");
        var args = new Dictionary<string, string>
        {
            ["exam-classes"] = $"examId={exam.Id}", ["exam-subjects"] = $"examId={exam.Id}", ["exam-toppers"] = $"examId={exam.Id}&top=5",
            ["exam-progress"] = $"classId={six.Id}&sectionId={six.Sections[0].Id}", ["payroll-register"] = "month=2026-11",
        };
        foreach (var r in cat.Reports)
        {
            var res = await Ok<ReportResult>(admin.GetAsync($"/api/v1/reports/{r.Key}?{args.GetValueOrDefault(r.Key, "")}"));
            Assert.Equal(r.Key, res.Key);
            Assert.NotEmpty(res.Columns);
            Assert.All(res.Rows, row => Assert.Equal(res.Columns.Count, row.Count));
            if (res.Totals is not null) Assert.Equal(res.Columns.Count, res.Totals.Count);
            if (res.Chart is not null) Assert.All(res.Chart.Values.Append(res.Chart.Label), k => Assert.Contains(res.Columns, c => c.Key == k));
        }
        // Missing required filters and bad values are explained.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.GetAsync("/api/v1/reports/exam-classes")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.GetAsync("/api/v1/reports/fees-modes?from=2026-12-10&to=2026-12-01")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.GetAsync("/api/v1/reports/birthdays?month=13-2026")).StatusCode);
    }

    [Fact]
    public async Task Figures_agree_with_the_records()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        // Strength = active students on the roll.
        var strength = await Ok<ReportResult>(admin.GetAsync("/api/v1/reports/students-strength"));
        var onRoll = await InSchoolAsync(s => s.Get<AppDbContext>().StudentEnrollments.CountAsync(e => e.IsCurrent && e.AcademicSession.IsCurrent && e.Student.Status == StudentStatus.Active));
        var totalCol = strength.Columns.ToList().FindIndex(c => c.Key == "total");
        Assert.Equal(onRoll, (int)Num(strength.Totals![totalCol]));
        Assert.Equal(onRoll, strength.Rows.Sum(r => (int)Num(r[totalCol])));

        // Fee heads: collected = what the dues record as paid.
        var heads = await Ok<ReportResult>(admin.GetAsync("/api/v1/reports/fees-heads"));
        var paidCol = heads.Columns.ToList().FindIndex(c => c.Key == "paid");
        var paid = await InSchoolAsync(s =>
        {
            var db = s.Get<AppDbContext>();
            return db.FeeDemands.Where(d => db.AcademicSessions.Any(x => x.Id == d.AcademicSessionId && x.IsCurrent)
                && (d.Status == DemandStatus.Unpaid || d.Status == DemandStatus.PartiallyPaid || d.Status == DemandStatus.Paid)).SumAsync(d => d.PaidAmount);
        });
        Assert.Equal(paid, Num(heads.Totals![paidCol]));

        // Modes: total = payments in the range (reversals included as negatives).
        var modes = await Ok<ReportResult>(admin.GetAsync("/api/v1/reports/fees-modes?from=2026-04-01&to=2026-12-31&group=month"));
        var total = await InSchoolAsync(s => s.Get<AppDbContext>().FeePayments.Where(p => p.PaidAt >= new DateTime(2026, 3, 31, 18, 30, 0, DateTimeKind.Utc) && p.PaidAt < new DateTime(2026, 12, 31, 18, 30, 0, DateTimeKind.Utc)).SumAsync(p => p.Amount));
        Assert.Equal(total, Num(modes.Totals![modes.Columns.ToList().FindIndex(c => c.Key == "total")]));

        // Exam results by class = the class analysis of the exam module.
        var opts = await Ok<ReportOptions>(admin.GetAsync("/api/v1/reports/options"));
        var exam = opts.Exams.First(e => e.Published);
        var byClass = await Ok<ReportResult>(admin.GetAsync($"/api/v1/reports/exam-classes?examId={exam.Id}"));
        var row = byClass.Rows.First(r => Num(r[1]) > 0);
        var cls = opts.Classes.Single(c => c.Name == row[0]!.ToString());
        var analysis = await Ok<ExamAnalysis>(admin.GetAsync($"/api/v1/exams/{exam.Id}/classes/{cls.Id}/analysis"));
        Assert.Equal(analysis.Students, (int)Num(row[1]));
        Assert.Equal(analysis.PassPercent, Num(row[3]));
    }

    [Fact]
    public async Task Excel_and_pdf_exports()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var xlsx = await admin.GetAsync("/api/v1/reports/students-directory/excel");
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", xlsx.Content.Headers.ContentType!.MediaType);
        var bytes = await xlsx.Content.ReadAsByteArrayAsync();
        Assert.Equal((byte)'P', bytes[0]);   // zip
        var pdf = await admin.GetAsync("/api/v1/reports/fees-monthly/pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType!.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString((await pdf.Content.ReadAsByteArrayAsync())[..4]));
        var wide = await admin.GetAsync("/api/v1/reports/payroll-register/pdf?month=2026-11");
        Assert.Equal(HttpStatusCode.OK, wide.StatusCode);
    }

    [Fact]
    public async Task Saved_reports_private_and_shared()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var principal = await api.ClientForAsync(Demo, "principal@demo-school.in");
        var accounts = await api.ClientForAsync(Demo, "accounts@demo-school.in");
        var mine = await Ok<SavedReportView>(admin.PostAsJsonAsync("/api/v1/reports/saved", new SaveReportRequest("fees-modes", "December by month", new Dictionary<string, string?> { ["from"] = "2026-12-01", ["group"] = "month", ["to"] = "" }, false), J));
        Assert.Equal("Collection by payment mode", mine.ReportTitle);
        Assert.False(mine.Filters.ContainsKey("to"));
        var shared = await Ok<SavedReportView>(admin.PostAsJsonAsync("/api/v1/reports/saved", new SaveReportRequest("exam-classes", "Class results", new Dictionary<string, string?>(), true), J));
        var forPrincipal = await Ok<List<SavedReportView>>(principal.GetAsync("/api/v1/reports/saved"));
        Assert.Contains(forPrincipal, s => s.Id == shared.Id && !s.Mine && s.Owner == "Demo School Admin");
        Assert.DoesNotContain(forPrincipal, s => s.Id == mine.Id);
        // The accountant can't run exam reports, so doesn't see the shared one either.
        Assert.DoesNotContain(await Ok<List<SavedReportView>>(accounts.GetAsync("/api/v1/reports/saved")), s => s.Id == shared.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await accounts.PostAsJsonAsync("/api/v1/reports/saved", new SaveReportRequest("exam-classes", "x", new Dictionary<string, string?>(), false), J)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync("/api/v1/reports/saved", new SaveReportRequest("fees-modes", "", new Dictionary<string, string?>(), false), J)).StatusCode);
        var library = await api.ClientForAsync(Demo, "library@demo-school.in");
        var accShared = await Ok<SavedReportView>(accounts.PostAsJsonAsync("/api/v1/reports/saved", new SaveReportRequest("students-strength", "Strength", new Dictionary<string, string?>(), true), J));
        Assert.Contains(await Ok<List<SavedReportView>>(library.GetAsync("/api/v1/reports/saved")), s => s.Id == accShared.Id);
        Assert.Equal(HttpStatusCode.Forbidden, (await library.DeleteAsync($"/api/v1/reports/saved/{accShared.Id}")).StatusCode);   // not the owner, no school.manage
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/reports/saved/{shared.Id}")).StatusCode);
        Assert.Contains((await Ok<ReportCatalog>(admin.GetAsync("/api/v1/reports"))).Saved, s => s.Id == mine.Id);
    }

    [Fact]
    public async Task Dashboard_sections_follow_permissions_and_weekly_digest()
    {
        var admin = await Ok<Dashboard>((await api.ClientForAsync(Demo, "admin@demo-school.in")).GetAsync("/api/v1/dashboard"));
        Assert.Equal(["students", "attendance", "staff", "fees", "exams", "admissions", "library", "transport"], admin.Sections);
        var students = admin.Kpis.First(k => k.Label == "Students");
        Assert.Equal((await InSchoolAsync(s => s.Get<AppDbContext>().StudentEnrollments.CountAsync(e => e.IsCurrent && e.AcademicSession.IsCurrent && e.Student.Status == StudentStatus.Active))).ToString("#,##0"), students.Value);
        Assert.Contains(admin.Charts, c => c.Key == "fees" && c.Labels.Count == 6);
        Assert.Contains(admin.Alerts, a => a.Href == "/transport/fleet");

        var accounts = await Ok<Dashboard>((await api.ClientForAsync(Demo, "accounts@demo-school.in")).GetAsync("/api/v1/dashboard"));
        Assert.Contains("fees", accounts.Sections);
        Assert.DoesNotContain("library", accounts.Sections);
        Assert.DoesNotContain("attendance", accounts.Sections);
        Assert.Equal(HttpStatusCode.Forbidden, (await (await api.ClientForAsync(Demo, "teacher@demo-school.in")).GetAsync("/api/v1/dashboard")).StatusCode);

        var job = api.Services.GetRequiredService<ReportDigestJob>();
        var first = await job.RunOnceAsync(true, CancellationToken.None);
        Assert.True(first >= 4);   // admin, principal, accountant, librarian, transport manager
        var notice = await InSchoolAsync(s => s.Get<AppDbContext>().Notifications.Where(n => n.Type == "REPORT_WEEKLY").OrderBy(n => n.CreatedAt).FirstAsync());
        Assert.Contains("Students:", notice.Body);
        Assert.Contains("Fees received today", notice.Body);
        Assert.Contains("Results ·", notice.Body);
        Assert.Equal(0, await job.RunOnceAsync(true, CancellationToken.None));   // same week: no repeats
    }
}
