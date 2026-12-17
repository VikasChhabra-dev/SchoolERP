using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Reports;

using P = PermissionCatalog.Codes;

/// <summary>Renders any report result as a PDF table (Infrastructure).</summary>
public interface IReportPdf
{
    byte[] Render(ReportResult report, SchoolHeader school, IReadOnlyList<string> filterLines);
}

/// <summary>
/// The report catalogue: who may see which report (reports.read plus the module's permission), running a report with its filters,
/// and the same result as Excel or PDF. Each report is an <see cref="IReport"/>; the website draws its filters, table and chart from the result.
/// </summary>
public sealed class ReportService(IEnumerable<IReport> reports, ICurrentUser caller, IAppDbContext db, ISpreadsheet sheets, IReportPdf pdf, SchoolHeaderProvider header)
{
    public bool CanUseReports => caller.HasPermission(P.ReportsRead);

    private bool Allowed(ReportDefinition d) => CanUseReports && d.AnyOf.Any(caller.HasPermission);

    public IReadOnlyList<IReport> Visible => reports.Where(r => Allowed(r.Definition)).ToList();

    public IReport Find(string key)
    {
        var r = reports.FirstOrDefault(x => x.Definition.Key == key) ?? throw new NotFoundException("Report");
        if (!Allowed(r.Definition)) throw new ForbiddenException("You don't have access to this report.");
        return r;
    }

    public async Task<ReportCatalog> CatalogAsync(SavedReportService saved, CancellationToken ct)
    {
        if (!CanUseReports) throw new ForbiddenException();
        var items = Visible.Select(r => new ReportCatalogItem(r.Definition.Key, r.Definition.Category, r.Definition.Title, r.Definition.Description, r.Definition.Filters)).ToList();
        return new ReportCatalog(items, ModuleLinks(), await saved.ListAsync(ct));
    }

    /// <summary>Reports that stay on their module's page, listed for the permissions the caller has.</summary>
    private List<ModuleReportLink> ModuleLinks()
    {
        var all = new (string Perm, ModuleReportLink Link)[]
        {
            (P.AttendanceRead, new("Attendance", "Daily attendance", "Which sections are marked today, absentees and late comers", "/attendance/reports")),
            (P.AttendanceRead, new("Attendance", "Monthly register", "A section's register for a month, day by day", "/attendance/reports?tab=monthly")),
            (P.AttendanceRead, new("Attendance", "Low attendance", "Students below the attendance threshold, with parent contacts", "/attendance/reports?tab=low")),
            (P.ExamsRead, new("Examinations", "Result sheet and class analysis", "Marks, ranks, toppers and grade spread for one class and exam", "/examinations")),
            (P.FinanceReports, new("Fees & finance", "Collection report", "Receipts by date, cashier, mode and head", "/fees/reports")),
            (P.FinanceReports, new("Fees & finance", "Defaulters", "Students with overdue fees, with reminders", "/fees/reports?tab=defaulters")),
            (P.FinanceReports, new("Fees & finance", "Fee summary", "Demand, concession, collection and outstanding by class and head", "/fees/reports?tab=summary")),
            (P.FinanceReports, new("Fees & finance", "Concessions", "Concessions and discounts given", "/fees/reports?tab=concessions")),
            (P.FinanceReports, new("Fees & finance", "Bank reconciliation", "Gateway settlements matched to payments", "/fees/reconciliation")),
            (P.HomeworkRead, new("Academics", "Homework reports", "Homework given and submission rates by section", "/homework/reports")),
            (P.TimetableRead, new("Academics", "Teacher load and cover", "Periods per teacher and substitution coverage", "/timetable/reports")),
            (P.LibraryManage, new("Library & transport", "Loans and fines", "Books on loan, overdue, fines", "/library/loans")),
            (P.TransportManage, new("Library & transport", "Riders and route sheets", "Students on transport by route and stop", "/transport/riders")),
            (P.AdmissionsManage, new("Admissions", "Applications (Excel)", "All applications with status, fee and documents", "/admissions/applications")),
        };
        return all.Where(a => caller.HasPermission(a.Perm)).Select(a => a.Link).ToList();
    }

    public async Task<ReportResult> RunAsync(string key, ReportArgs args, CancellationToken ct) => await Find(key).RunAsync(args, ct);

    /// <summary>Readable filter lines for exports ("Class: Class 6", "From: 01 Dec 2026").</summary>
    public async Task<List<string>> FilterLinesAsync(IReport report, ReportArgs args, CancellationToken ct)
    {
        var lines = new List<string>();
        foreach (var f in report.Definition.Filters)
        {
            if (args.Get(f.Key) is not { } v) continue;
            string shown = v;
            if (Guid.TryParse(v, out var id))
                shown = f.Kind switch
                {
                    "session" => await db.AcademicSessions.Where(s => s.Id == id).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? v,
                    "class" => await db.Classes.Where(s => s.Id == id).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? v,
                    "section" => await db.Sections.Where(s => s.Id == id).Select(s => s.Class.Name + " " + s.Name).FirstOrDefaultAsync(ct) ?? v,
                    "exam" => await db.Examinations.Where(s => s.Id == id).Select(s => s.Name).FirstOrDefaultAsync(ct) ?? v,
                    _ => v
                };
            else if (f.Options?.FirstOrDefault(o => o.Value == v) is { } o) shown = o.Label;
            else if (f.Kind == "date" && DateOnly.TryParse(v, CultureInfo.InvariantCulture, out var d)) shown = d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            lines.Add($"{f.Label}: {shown}");
        }
        return lines;
    }

    public async Task<(byte[] Content, string FileName)> ExcelAsync(string key, ReportArgs args, CancellationToken ct)
    {
        var report = Find(key);
        var r = await report.RunAsync(args, ct);
        var rows = r.Rows.Select(row => (IReadOnlyList<object?>)row.Select(Cell).ToList()).ToList();
        if (r.Totals is not null) rows.Add(r.Totals.Select(Cell).ToList());
        var notes = new List<string> { r.Title, r.Subtitle };
        notes.AddRange(await FilterLinesAsync(report, args, ct));
        notes.AddRange(r.Kpis.Select(k => $"{k.Label}: {k.Value}{(k.Hint is null ? "" : $" ({k.Hint})")}"));
        notes.AddRange(r.Notes);
        notes.Add($"Generated {r.GeneratedAt:yyyy-MM-dd HH:mm} UTC");
        var name = r.Title.Length > 31 ? r.Title[..31] : r.Title;
        return (sheets.Write([new Sheet(SafeSheet(name), r.Columns.Select(c => c.Label).ToList(), rows, notes)]), $"{key}-{DateTime.UtcNow:yyyyMMdd}.xlsx");
    }

    public async Task<(byte[] Content, string FileName)> PdfAsync(string key, ReportArgs args, CancellationToken ct)
    {
        var report = Find(key);
        var r = await report.RunAsync(args, ct);
        return (pdf.Render(r, await header.GetAsync(ct), await FilterLinesAsync(report, args, ct)), $"{key}-{DateTime.UtcNow:yyyyMMdd}.pdf");
    }

    private static object? Cell(object? v) => v switch { decimal d => Math.Round(d, 2), _ => v };
    private static string SafeSheet(string s) => new(s.Select(c => "[]:*?/\\".Contains(c) ? '-' : c).ToArray());

    public async Task<ReportOptions> OptionsAsync(Guid? sessionId, CancellationToken ct)
    {
        if (!CanUseReports) throw new ForbiddenException();
        var sessions = await db.AcademicSessions.AsNoTracking().OrderByDescending(s => s.StartDate).Select(s => new OptionSession(s.Id, s.Name, s.IsCurrent)).ToListAsync(ct);
        var sid = sessionId ?? sessions.FirstOrDefault(s => s.IsCurrent)?.Id;
        var sections = await db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == sid).Select(s => new { s.Id, s.Name, s.ClassId }).ToListAsync(ct);
        var classes = await db.Classes.AsNoTracking().OrderBy(c => c.DisplayOrder).Select(c => new { c.Id, c.Name, c.DisplayOrder }).ToListAsync(ct);
        var exams = caller.HasPermission(P.ExamsRead)
            ? await db.Examinations.AsNoTracking().Where(e => e.AcademicSessionId == sid).OrderByDescending(e => e.StartDate)
                .Select(e => new OptionExam(e.Id, e.Name, e.ResultStatus == ResultStatus.Published)).ToListAsync(ct)
            : [];
        return new ReportOptions(sessions, sid, classes.Select(c => new OptionClass(c.Id, c.Name, c.DisplayOrder,
            sections.Where(s => s.ClassId == c.Id).OrderBy(s => s.Name).Select(s => new OptionSection(s.Id, s.Name)).ToList())).ToList(), exams);
    }
}

/// <summary>Saved report views: private to their owner, or shared with everyone who can run the report.</summary>
public sealed class SavedReportService(IAppDbContext db, ICurrentUser caller, IEnumerable<IReport> reports)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private Guid Me => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");

    private bool CanRun(string key) => caller.HasPermission(P.ReportsRead)
        && reports.FirstOrDefault(r => r.Definition.Key == key) is { } r && r.Definition.AnyOf.Any(caller.HasPermission);

    public async Task<IReadOnlyList<SavedReportView>> ListAsync(CancellationToken ct)
    {
        var me = Me;
        var rows = await db.SavedReports.AsNoTracking().Where(s => s.UserId == me || s.IsShared).OrderBy(s => s.Name)
            .Select(s => new { s.Id, s.ReportKey, s.Name, s.FiltersJson, s.IsShared, s.UserId, s.CreatedAt, Owner = db.Users.Where(u => u.Id == s.UserId).Select(u => u.FullName).FirstOrDefault() })
            .ToListAsync(ct);
        var titles = reports.ToDictionary(r => r.Definition.Key, r => r.Definition.Title);
        return rows.Where(r => CanRun(r.ReportKey)).Select(r => new SavedReportView(r.Id, r.ReportKey, titles.GetValueOrDefault(r.ReportKey, r.ReportKey), r.Name,
            JsonSerializer.Deserialize<Dictionary<string, string?>>(r.FiltersJson, Json) ?? [], r.IsShared, r.UserId == me, r.Owner, r.CreatedAt)).ToList();
    }

    public async Task<SavedReportView> SaveAsync(SaveReportRequest req, CancellationToken ct)
    {
        if (!CanRun(req.ReportKey)) throw new ForbiddenException("You don't have access to this report.");
        var me = Me;
        if (await db.SavedReports.CountAsync(s => s.UserId == me, ct) >= 50) throw new BusinessRuleException("You can keep up to 50 saved reports. Delete some first.");
        var filters = req.Filters.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
        var row = new SavedReport { UserId = me, ReportKey = req.ReportKey, Name = req.Name.Trim(), FiltersJson = JsonSerializer.Serialize(filters, Json), IsShared = req.Shared };
        db.SavedReports.Add(row);
        await db.SaveChangesAsync(ct);
        return (await ListAsync(ct)).First(s => s.Id == row.Id);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var row = await db.SavedReports.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Saved report");
        if (row.UserId != Me && !caller.HasPermission(P.SchoolManage)) throw new ForbiddenException("Only its owner can delete a saved report.");
        db.SavedReports.Remove(row);
        await db.SaveChangesAsync(ct);
    }
}
