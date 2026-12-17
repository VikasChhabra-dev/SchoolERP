using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Reports;

namespace SchoolERP.Infrastructure.Reports;

/// <summary>Any catalogue report as an A4 PDF: school header, filters, key figures, the table with totals, notes and page numbers. Wide tables print landscape.</summary>
public sealed class ReportPdf : IReportPdf
{
    private static readonly CultureInfo In = CultureInfo.GetCultureInfo("en-IN");

    public static string Format(object? v, string type) => v switch
    {
        null => "",
        DateOnly d => d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("dd-MM-yyyy HH:mm", CultureInfo.InvariantCulture),
        decimal m when type == "money" => m.ToString("#,##0", In),
        decimal p when type == "percent" => $"{p:0.#}%",
        decimal n => n.ToString("#,##0.##", In),
        int n => n.ToString("#,##0", In),
        long n => n.ToString("#,##0", In),
        _ => v.ToString() ?? ""
    };

    public byte[] Render(ReportResult r, SchoolHeader school, IReadOnlyList<string> filterLines) => Document.Create(doc => doc.Page(page =>
    {
        var wide = r.Columns.Count > 7;
        page.Size(wide ? PageSizes.A4.Landscape() : PageSizes.A4);
        page.Margin(24);
        page.DefaultTextStyle(t => t.FontSize(wide ? 7.5f : 8.5f).FontColor(Colors.Grey.Darken4));
        page.Header().Element(c => Pdf.Header(c, school, r.Title.ToUpperInvariant()));
        page.Content().PaddingTop(8).Column(col =>
        {
            col.Spacing(6);
            col.Item().Text(t =>
            {
                t.Span(r.Subtitle).SemiBold();
                if (filterLines.Count > 0) t.Span("  ·  " + string.Join("  ·  ", filterLines)).FontColor(Colors.Grey.Darken1);
            });
            if (r.Kpis.Count > 0)
                col.Item().Row(row =>
                {
                    foreach (var k in r.Kpis.Take(6))
                        row.RelativeItem().Border(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(5).Column(c =>
                        {
                            c.Item().Text(k.Label).FontSize(7).FontColor(Colors.Grey.Darken1);
                            c.Item().Text(k.Value).FontSize(11).Bold();
                            if (k.Hint is not null) c.Item().Text(k.Hint).FontSize(6.5f).FontColor(Colors.Grey.Darken1);
                        });
                });
            if (r.Rows.Count == 0) { col.Item().PaddingTop(10).Text("Nothing to show for these filters.").Italic(); return; }
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c =>
                {
                    foreach (var column in r.Columns)
                        if (column.Type is "text") c.RelativeColumn(column.Key is "name" or "address" or "topper" or "list" or "detail" or "parent" ? 3 : 2);
                        else c.RelativeColumn(1);
                });
                table.Header(h =>
                {
                    foreach (var column in r.Columns)
                    {
                        var cell = h.Cell().Background(Pdf.Primary).Padding(3);
                        (column.Type is "text" or "date" ? cell : cell.AlignRight()).Text(column.Label).FontColor(Colors.White).Bold();
                    }
                });
                var i = 0;
                foreach (var row in r.Rows)
                {
                    var shade = i++ % 2 == 1;
                    for (var c = 0; c < r.Columns.Count; c++)
                    {
                        var cell = table.Cell().Background(shade ? Colors.Grey.Lighten4 : Colors.White).BorderBottom(0.3f).BorderColor(Colors.Grey.Lighten2).Padding(3);
                        (r.Columns[c].Type is "text" or "date" ? cell : cell.AlignRight()).Text(Format(row[c], r.Columns[c].Type));
                    }
                }
                if (r.Totals is not null)
                    for (var c = 0; c < r.Columns.Count; c++)
                    {
                        var cell = table.Cell().Background(Colors.Grey.Lighten3).Padding(3);
                        (r.Columns[c].Type is "text" or "date" ? cell : cell.AlignRight()).Text(Format(r.Totals[c], r.Columns[c].Type)).Bold();
                    }
            });
            foreach (var n in r.Notes) col.Item().Text(n).FontSize(7).FontColor(Colors.Grey.Darken1);
        });
        page.Footer().Row(row =>
        {
            row.RelativeItem().Text($"Generated {r.GeneratedAt:dd MMM yyyy HH:mm} UTC").FontSize(7).FontColor(Colors.Grey.Darken1);
            row.RelativeItem().AlignRight().Text(t => { t.Span("Page ").FontSize(7); t.CurrentPageNumber().FontSize(7); t.Span(" of ").FontSize(7); t.TotalPages().FontSize(7); });
        });
    })).GeneratePdf();
}
