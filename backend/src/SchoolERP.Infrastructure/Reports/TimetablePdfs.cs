using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Timetabling;

namespace SchoolERP.Infrastructure.Reports;

/// <summary>A4 landscape weekly grid: bell-schedule rows by working-day columns.</summary>
public sealed class TimetablePdf : ITimetablePdf
{
    public TimetablePdf(Microsoft.Extensions.Configuration.IConfiguration config) => Pdf.ApplyLicense(config);

    public byte[] Render(TimetablePrint p, SchoolHeader school) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4.Landscape());
        page.Margin(24);
        page.DefaultTextStyle(t => t.FontSize(8.5f).FontColor(Colors.Grey.Darken4));
        page.Header().Element(c => Pdf.Header(c, school, p.Title.ToUpperInvariant()));
        page.Content().PaddingTop(8).Column(col =>
        {
            col.Spacing(6);
            if (p.Subtitle is { Length: > 0 }) col.Item().Text(p.Subtitle).SemiBold();
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(cols =>
                {
                    cols.ConstantColumn(78);
                    foreach (var _ in p.Days) cols.RelativeColumn();
                });
                table.Header(h =>
                {
                    h.Cell().Background(Pdf.Primary).Padding(4).Text("Period").FontColor(Colors.White).Bold();
                    foreach (var d in p.Days) h.Cell().Background(Pdf.Primary).Padding(4).AlignCenter().Text(d.ToString()).FontColor(Colors.White).Bold();
                });
                foreach (var row in p.Rows)
                {
                    if (row.IsBreak)
                    {
                        table.Cell().ColumnSpan((uint)p.Days.Count + 1).Background(Colors.Grey.Lighten3).PaddingVertical(2).PaddingHorizontal(4)
                            .Text($"{row.Label}  ·  {row.Time}").FontSize(7.5f).Italic().FontColor(Colors.Grey.Darken2);
                        continue;
                    }
                    table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Column(c =>
                    {
                        c.Item().Text(row.Label).SemiBold();
                        c.Item().Text(row.Time).FontSize(7).FontColor(Colors.Grey.Darken1);
                    });
                    foreach (var cell in row.Cells)
                        table.Cell().BorderBottom(0.5f).BorderLeft(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Column(c =>
                        {
                            if (cell is null) return;
                            if (cell.NotHeld) { c.Item().AlignCenter().Text("—").FontColor(Colors.Grey.Lighten1); return; }
                            c.Item().Text(cell.Main).SemiBold();
                            if (cell.Sub is { Length: > 0 }) c.Item().Text(cell.Sub).FontSize(7).FontColor(Colors.Grey.Darken1);
                        });
                }
            });
            if (p.Note is { Length: > 0 }) col.Item().Text(p.Note).FontSize(7.5f).FontColor(Colors.Grey.Darken1);
        });
        page.Footer().AlignRight().Text(p.Footer).FontSize(7).FontColor(Colors.Grey.Darken1);
    })).GeneratePdf();
}

/// <summary>A4 portrait session calendar, one block per month.</summary>
public sealed class AcademicCalendarPdf : IAcademicCalendarPdf
{
    public AcademicCalendarPdf(Microsoft.Extensions.Configuration.IConfiguration config) => Pdf.ApplyLicense(config);

    private static string Colour(string kind) => kind switch { "holiday" => "#DC2626", "exam" => "#7C3AED", "paper" => "#7C3AED", "event" => "#0F766E", _ => "#334155" };

    public byte[] Render(AcademicCalendarPrint p, SchoolHeader school) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(28);
        page.DefaultTextStyle(t => t.FontSize(9).FontColor(Colors.Grey.Darken4));
        page.Header().Element(c => Pdf.Header(c, school, p.Title.ToUpperInvariant()));
        page.Content().PaddingTop(8).Column(col =>
        {
            col.Spacing(8);
            col.Item().Row(r =>
            {
                r.RelativeItem().Text(p.Subtitle).SemiBold();
                r.RelativeItem().AlignRight().Text($"{p.WorkingDays} working days");
            });
            col.Item().Row(r =>
            {
                foreach (var (label, kind) in new[] { ("Holiday", "holiday"), ("Exam", "exam"), ("Event", "event") })
                    r.AutoItem().PaddingRight(12).Row(x => { x.ConstantItem(8).Height(8).Background(Colour(kind)); x.AutoItem().PaddingLeft(4).Text(label).FontSize(8); });
            });
            foreach (var m in p.Months)
                col.Item().ShowEntire().Border(0.5f).BorderColor(Colors.Grey.Lighten2).Column(box =>
                {
                    box.Item().Background(Colors.Grey.Lighten4).Padding(5).Row(r =>
                    {
                        r.RelativeItem().Text(m.Month).Bold().FontColor(Pdf.Primary);
                        r.AutoItem().Text($"{m.WorkingDays} working days").FontSize(8).FontColor(Colors.Grey.Darken1);
                    });
                    if (m.Items.Count == 0) box.Item().Padding(5).Text("No holidays, exams or events.").FontSize(8).FontColor(Colors.Grey.Darken1);
                    foreach (var i in m.Items)
                        box.Item().PaddingHorizontal(5).PaddingVertical(2).Row(r =>
                        {
                            r.ConstantItem(4).Background(Colour(i.Kind));
                            r.ConstantItem(96).PaddingLeft(6).Text(i.Dates).FontSize(8.5f);
                            r.RelativeItem().Text(i.Title);
                        });
                });
        });
        page.Footer().Row(r =>
        {
            r.RelativeItem().Text(p.Footer).FontSize(7).FontColor(Colors.Grey.Darken1);
            r.AutoItem().Text(t => { t.CurrentPageNumber().FontSize(7); t.Span(" / ").FontSize(7); t.TotalPages().FontSize(7); });
        });
    })).GeneratePdf();
}
