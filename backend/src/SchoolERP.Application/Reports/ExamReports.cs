using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Reports;

using P = PermissionCatalog.Codes;

/// <summary>Shared lookups for exam reports; marks always go through the result engine (same numbers as the result sheet).</summary>
public sealed class ExamReportData(IAppDbContext db, ResultService results)
{
    public async Task<Examination> ExamAsync(ReportArgs args, CancellationToken ct)
    {
        var id = args.Require("examId", "examination");
        return await db.Examinations.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException("Examination");
    }

    public async Task<List<(Guid Id, string Name)>> ClassesAsync(Guid examId, Guid? only, CancellationToken ct)
    {
        var ids = await db.ExaminationSubjects.AsNoTracking().Where(s => s.ExaminationId == examId).Select(s => s.ClassId).Distinct().ToListAsync(ct);
        if (only is { } o) ids = ids.Where(i => i == o).ToList();
        return (await db.Classes.AsNoTracking().Where(c => ids.Contains(c.Id)).OrderBy(c => c.DisplayOrder).Select(c => new { c.Id, c.Name }).ToListAsync(ct))
            .Select(c => (c.Id, c.Name)).ToList();
    }

    public Task<ResultSheet> SheetAsync(Guid examId, Guid classId, CancellationToken ct) => results.ResultSheetAsync(examId, classId, ct);
    public Task<ExamAnalysis> AnalysisAsync(Guid examId, Guid classId, CancellationToken ct) => results.AnalysisAsync(examId, classId, ct);

    /// <summary>A student with at least one mark (or absent/exempt) entered; empty rows of an exam still being marked are left out.</summary>
    public static bool Entered(ResultRow r) => r.TotalMax > 0 && r.SubjectMarks.Any(m => !string.IsNullOrEmpty(m));

    public static string State(Examination e) => e.ResultStatus == ResultStatus.Published ? "Published results" : "Results not yet published (marks so far)";
    public static ReportFilter ExamFilter => new("examId", "Examination", "exam", true);
}

/// <summary>Pass rate, average and toppers of every class in an exam.</summary>
public sealed class ExamClassReport(ExamReportData data, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("exam-classes", "Examinations", "Exam results by class",
        "For one examination: students, pass rate, average, distinctions and the topper of each class.", [ReportContext.SessionFilter, ExamReportData.ExamFilter], [P.ExamsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var exam = await data.ExamAsync(args, ct);
        var t = new ReportTable().Text("class", "Class").Number("students", "Students", true).Number("passed", "Passed", true).Percent("pass", "Pass rate")
            .Percent("average", "Average").Percent("highest", "Highest").Number("distinction", "75% and above", true).Text("topper", "Topper");
        int all = 0, passed = 0; decimal sum = 0;
        foreach (var (id, name) in await data.ClassesAsync(exam.Id, null, ct))
        {
            var sheet = await data.SheetAsync(exam.Id, id, ct);
            var st = sheet.Students.Where(ExamReportData.Entered).ToList();
            if (st.Count == 0) { t.Add(name, 0, 0, null, null, null, 0, null); continue; }
            var top = st.OrderByDescending(s => s.Percentage).First();
            all += st.Count; passed += st.Count(s => s.Passed); sum += st.Sum(s => s.Percentage);
            t.Add(name, st.Count, st.Count(s => s.Passed), R.Pct(st.Count(s => s.Passed), st.Count), Math.Round(st.Average(s => s.Percentage), 1), top.Percentage,
                st.Count(s => s.Percentage >= 75), $"{top.FullName} ({top.SectionName}) {top.Percentage:0.#}%");
        }
        t.Kpi("Students", R.Num(all)); t.Kpi("Pass rate", $"{R.Pct(passed, all) ?? 0}%"); t.Kpi("School average", all == 0 ? "—" : $"{Math.Round(sum / all, 1)}%");
        t.Note(ExamReportData.State(exam));
        return t.Build(Definition, exam.Name, clock, new ReportChart("bar", "class", ["average", "pass"], "Average and pass rate by class"),
            new Dictionary<string, object?> { ["pass"] = R.Pct(passed, all), ["average"] = all == 0 ? null : Math.Round(sum / all, 1), ["topper"] = null });
    }
}

/// <summary>Subject-wise analysis across classes.</summary>
public sealed class ExamSubjectReport(ExamReportData data, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("exam-subjects", "Examinations", "Subject analysis",
        "For one examination: each subject's appeared, absent, pass rate, average and highest marks, class by class.",
        [ReportContext.SessionFilter, ExamReportData.ExamFilter, ReportContext.ClassFilter()], [P.ExamsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var exam = await data.ExamAsync(args, ct);
        var t = new ReportTable().Text("class", "Class").Text("subject", "Subject").Number("max", "Max marks").Number("appeared", "Appeared", true).Number("absent", "Absent", true)
            .Number("passed", "Passed", true).Percent("pass", "Pass rate").Number("average", "Average").Number("highest", "Highest").Number("lowest", "Lowest");
        var weakest = new List<(string Label, decimal Pass)>();
        foreach (var (id, name) in await data.ClassesAsync(exam.Id, args.Guid("classId"), ct))
        {
            var a = await data.AnalysisAsync(exam.Id, id, ct);
            foreach (var s in a.Subjects)
            {
                t.Add(name, s.SubjectName, s.MaxMarks, s.Appeared, s.Absent, s.Passed, s.PassPercent, s.Average, s.Highest, s.Lowest);
                if (s.PassPercent is { } p && s.Appeared > 0) weakest.Add(($"{name} {s.SubjectName}", p));
            }
        }
        if (weakest.Count > 0)
        {
            var w = weakest.OrderBy(x => x.Pass).First();
            t.Kpi("Lowest pass rate", $"{w.Pass:0.#}%", w.Label);
        }
        t.Note(ExamReportData.State(exam));
        return t.Build(Definition, exam.Name, clock, showTotals: false);
    }
}

/// <summary>The top students of each class.</summary>
public sealed class ExamTopperReport(ExamReportData data, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("exam-toppers", "Examinations", "Toppers",
        "The highest-scoring students of each class in an examination (ties share a rank).",
        [ReportContext.SessionFilter, ExamReportData.ExamFilter, new("top", "Students per class", "choice", false, "3", [new("3", "Top 3"), new("5", "Top 5"), new("10", "Top 10")])], [P.ExamsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var exam = await data.ExamAsync(args, ct);
        var n = Math.Clamp(args.Int("top") ?? 3, 1, 20);
        var t = new ReportTable().Text("class", "Class").Number("rank", "Rank").Text("name", "Student").Text("section", "Section").Text("admission", "Adm. no.")
            .Number("marks", "Marks").Percent("pct", "Percentage").Text("grade", "Grade");
        foreach (var (id, name) in await data.ClassesAsync(exam.Id, null, ct))
        {
            var ordered = (await data.SheetAsync(exam.Id, id, ct)).Students.Where(ExamReportData.Entered).OrderByDescending(s => s.Percentage).ToList();
            if (ordered.Count == 0) continue;
            var cutoff = ordered[Math.Min(n, ordered.Count) - 1].Percentage;
            var rank = 0; decimal? last = null; var i = 0;
            foreach (var s in ordered.TakeWhile(s => s.Percentage >= cutoff))
            {
                i++;
                if (s.Percentage != last) { rank = i; last = s.Percentage; }
                t.Add(name, rank, s.FullName, s.SectionName, s.AdmissionNumber, $"{s.TotalObtained:0.#} / {s.TotalMax:0.#}", s.Percentage, s.Grade);
            }
        }
        t.Note(ExamReportData.State(exam));
        return t.Build(Definition, exam.Name, clock, showTotals: false);
    }
}

/// <summary>Each student's percentage across the session's exams, for one section.</summary>
public sealed class ExamProgressReport(IAppDbContext db, ExamReportData data, ReportContext ctx, IClock clock) : IReport
{
    public ReportDefinition Definition { get; } = new("exam-progress", "Examinations", "Progress across exams",
        "One section's students with their percentage in every exam of the session, the average and the change from the first exam to the latest.",
        [ReportContext.SessionFilter, ReportContext.ClassFilter(true), new("sectionId", "Section", "section", true)], [P.ExamsRead]);

    public async Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct)
    {
        var session = await ctx.SessionAsync(args, ct);
        var sectionId = args.Require("sectionId", "section");
        var section = await db.Sections.AsNoTracking().Where(s => s.Id == sectionId).Select(s => new { s.ClassId, s.Name, Class = s.Class.Name }).FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Section");
        var exams = await db.Examinations.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.Subjects.Any(x => x.ClassId == section.ClassId))
            .OrderBy(e => e.StartDate).Select(e => new { e.Id, e.Name }).ToListAsync(ct);
        var t = new ReportTable().Number("roll", "Roll").Text("name", "Student");
        foreach (var e in exams) t.Percent($"e{e.Id:N}", e.Name);
        t.Percent("average", "Average").Number("change", "Change (points)");
        var sheets = new List<ResultSheet>();
        foreach (var e in exams) sheets.Add(await data.SheetAsync(e.Id, section.ClassId, ct));
        var students = sheets.SelectMany(s => s.Students).Where(s => s.SectionName == section.Name)
            .GroupBy(s => s.StudentId).Select(g => g.First()).OrderBy(s => s.RollNumber ?? int.MaxValue).ThenBy(s => s.FullName).ToList();
        foreach (var st in students)
        {
            var pcts = sheets.Select(sh => sh.Students.FirstOrDefault(x => x.StudentId == st.StudentId && ExamReportData.Entered(x))?.Percentage).ToList();
            var have = pcts.Where(p => p is not null).Select(p => p!.Value).ToList();
            var row = new List<object?> { st.RollNumber, st.FullName };
            row.AddRange(pcts.Cast<object?>());
            row.Add(have.Count == 0 ? null : Math.Round(have.Average(), 1));
            row.Add(have.Count >= 2 ? Math.Round(have[^1] - have[0], 1) : null);
            t.Add(row.ToArray());
        }
        if (exams.Count == 0) t.Note("No examinations for this class in the session yet.");
        return t.Build(Definition, $"{section.Class} {section.Name} · {session.Name}", clock, showTotals: false);
    }
}
