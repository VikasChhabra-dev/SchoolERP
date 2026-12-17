using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolERP.Application.Exams;

namespace SchoolERP.Infrastructure.Reports;

/// <summary>
/// A4 report card. QuestPDF's Community licence is free for organisations under USD 1M annual revenue; a larger operator
/// needs a commercial QuestPDF licence (set QuestPDF:License in configuration), see docs/ARCHITECTURE.md.
/// </summary>
public sealed class ReportCardPdf : IReportCardPdf
{
    private const string Primary = "#1D4ED8";

    public ReportCardPdf(Microsoft.Extensions.Configuration.IConfiguration config)
    {
        QuestPDF.Settings.License = string.Equals(config["QuestPDF:License"], "Professional", StringComparison.OrdinalIgnoreCase) ? LicenseType.Professional
            : string.Equals(config["QuestPDF:License"], "Enterprise", StringComparison.OrdinalIgnoreCase) ? LicenseType.Enterprise : LicenseType.Community;
    }

    public byte[] Render(ReportCardView c, SchoolHeader school) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(28);
        page.DefaultTextStyle(t => t.FontSize(9.5f).FontColor(Colors.Grey.Darken4));

        page.Header().Column(col =>
        {
            col.Item().Row(row =>
            {
                if (school.Logo is { Length: > 0 }) row.ConstantItem(56).Height(56).Image(school.Logo).FitArea();
                row.RelativeItem().PaddingLeft(school.Logo is { Length: > 0 } ? 10 : 0).Column(h =>
                {
                    h.Item().Text(school.Name).FontSize(17).Bold().FontColor(Primary);
                    h.Item().Text(school.Address).FontSize(8.5f);
                    h.Item().Text($"{school.Phone} · {school.Email}{(school.Affiliation is null ? "" : $" · {school.Board} Affiliation {school.Affiliation}")}").FontSize(8.5f);
                });
            });
            col.Item().PaddingTop(8).Background(Primary).Padding(6).AlignCenter()
                .Text($"REPORT CARD · {c.ExamName.ToUpperInvariant()} · SESSION {c.SessionName}").FontColor(Colors.White).Bold().FontSize(11);
        });

        page.Content().PaddingTop(10).Column(col =>
        {
            col.Spacing(10);
            col.Item().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8).Table(t =>
            {
                t.ColumnsDefinition(d => { d.RelativeColumn(1.2f); d.RelativeColumn(2); d.RelativeColumn(1.2f); d.RelativeColumn(2); });
                void Cell(string label, string? value)
                {
                    t.Cell().PaddingVertical(2).Text(label).FontColor(Colors.Grey.Darken1);
                    t.Cell().PaddingVertical(2).Text(value ?? "—").SemiBold();
                }
                Cell("Student", c.StudentName); Cell("Admission no.", c.AdmissionNumber);
                Cell("Class", $"{c.ClassName} {c.SectionName}"); Cell("Roll no.", c.RollNumber?.ToString());
                Cell("Father", c.FatherName); Cell("Mother", c.MotherName);
                Cell("Date of birth", c.DateOfBirth?.ToString("dd MMM yyyy")); Cell("Exam dates", $"{c.StartDate:dd MMM} – {c.EndDate:dd MMM yyyy}");
            });

            var hasPractical = c.Subjects.Any(s => s.PracticalMarks is not null);
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(d =>
                {
                    d.RelativeColumn(3);
                    d.RelativeColumn(1); d.RelativeColumn(1);
                    if (hasPractical) { d.RelativeColumn(1); d.RelativeColumn(1); }
                    d.RelativeColumn(1); d.RelativeColumn(1); d.RelativeColumn(1.2f);
                });
                t.Header(h =>
                {
                    void H(string text) => h.Cell().Background(Colors.Grey.Lighten3).Padding(4).Text(text).Bold().FontSize(8.5f);
                    H("Subject"); H("Max"); H("Pass");
                    if (hasPractical) { H("Theory"); H("Practical"); }
                    H("Total"); H("Grade"); H("Class highest");
                });
                foreach (var s in c.Subjects)
                {
                    IContainer Row(IContainer x) => x.BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).PaddingHorizontal(4);
                    t.Cell().Element(Row).Text(s.SubjectName);
                    t.Cell().Element(Row).Text(s.MaxMarks.ToString("0.##"));
                    t.Cell().Element(Row).Text(s.PassingMarks.ToString("0.##"));
                    if (hasPractical)
                    {
                        t.Cell().Element(Row).Text(s.IsExempt || s.IsAbsent ? "—" : s.TheoryMarks?.ToString("0.##") ?? "—");
                        t.Cell().Element(Row).Text(s.IsExempt || s.IsAbsent ? "—" : s.PracticalMarks?.ToString("0.##") ?? "—");
                    }
                    var total = t.Cell().Element(Row).Text(s.IsExempt ? "Exempt" : s.IsAbsent ? "Absent" : s.Total?.ToString("0.##") ?? "—");
                    if (!s.Passed) total.FontColor(Colors.Red.Darken2).Bold();
                    t.Cell().Element(Row).Text(s.Grade ?? "—").SemiBold();
                    t.Cell().Element(Row).Text(s.ClassHighest?.ToString("0.##") ?? "—");
                }
            });

            col.Item().Row(row =>
            {
                void Box(string label, string value, string? color = null)
                {
                    row.RelativeItem().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(6).Column(b =>
                    {
                        b.Item().Text(label).FontSize(8).FontColor(Colors.Grey.Darken1);
                        var text = b.Item().Text(value).FontSize(13).Bold();
                        if (color is not null) text.FontColor(color);
                    });
                }
                Box("Total", $"{c.TotalObtained:0.##} / {c.TotalMax:0.##}");
                Box("Percentage", $"{c.Percentage:0.##}%");
                Box("Grade", c.OverallGrade ?? "—");
                Box("Result", c.Passed ? "PASS" : $"NEEDS IMPROVEMENT ({c.FailedSubjects})", c.Passed ? Colors.Green.Darken2 : Colors.Red.Darken2);
                if (c.ClassRank is not null) Box("Class rank", $"{c.ClassRank} of {c.ClassSize}");
                if (c.PresentDays is not null) Box("Attendance", $"{c.PresentDays} / {c.WorkingDays}");
            });

            col.Item().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8).Column(r =>
            {
                r.Spacing(4);
                r.Item().Text(t => { t.Span("Class teacher's remarks: ").SemiBold(); t.Span(c.TeacherRemarks ?? "—"); });
                r.Item().Text(t => { t.Span("Principal's remarks: ").SemiBold(); t.Span(c.PrincipalRemarks ?? "—"); });
            });

            if (c.GradeScale.Count > 0)
                col.Item().Column(g =>
                {
                    g.Item().Text("Grading scale").SemiBold().FontSize(8.5f);
                    g.Item().Text(string.Join("   ", c.GradeScale.Select(b => $"{b.Grade}: {b.MinPercent:0.##}–{b.MaxPercent:0.##}%"))).FontSize(8).FontColor(Colors.Grey.Darken1);
                });
        });

        page.Footer().Column(f =>
        {
            f.Item().PaddingTop(30).Row(row =>
            {
                row.RelativeItem().AlignLeft().Text($"Class teacher{(c.ClassTeacherName is null ? "" : $" ({c.ClassTeacherName})")}").FontSize(8.5f);
                row.RelativeItem().AlignCenter().Text("Parent").FontSize(8.5f);
                row.RelativeItem().AlignRight().Text("Principal").FontSize(8.5f);
            });
            f.Item().PaddingTop(6).AlignCenter().Text($"Published {c.PublishedAt?.ToString("dd MMM yyyy") ?? "— provisional, not yet published"} · Generated by SchoolERP")
                .FontSize(7.5f).FontColor(Colors.Grey.Darken1);
        });
    })).GeneratePdf();
}
