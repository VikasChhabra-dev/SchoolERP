using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Transport;

namespace SchoolERP.Infrastructure.Reports;

/// <summary>A4 portrait route sheet for the driver and attendant: stops in order with times, and the students at each stop with a parent's mobile.</summary>
public sealed class RouteSheetPdf : IRouteSheetPdf
{
    public RouteSheetPdf(Microsoft.Extensions.Configuration.IConfiguration config) => Pdf.ApplyLicense(config);

    public byte[] Render(RouteSheet r, SchoolHeader school) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(28);
        page.DefaultTextStyle(t => t.FontSize(9).FontColor(Colors.Grey.Darken4));
        page.Header().Element(c => Pdf.Header(c, school, $"ROUTE SHEET · {r.Route.ToUpperInvariant()}"));
        page.Content().PaddingTop(8).Column(col =>
        {
            col.Spacing(6);
            col.Item().Row(row =>
            {
                row.RelativeItem().Text(t => { t.Span("Vehicle: ").SemiBold(); t.Span($"{r.Vehicle ?? "—"} ({r.Capacity} seats)"); });
                row.RelativeItem().Text(t => { t.Span("Driver: ").SemiBold(); t.Span($"{r.Driver ?? "—"} {r.DriverMobile}"); });
                row.RelativeItem().Text(t => { t.Span("Attendant: ").SemiBold(); t.Span($"{r.Attendant ?? "—"} {r.AttendantMobile}"); });
            });
            col.Item().Text($"As on {r.Date:dd MMM yyyy} · {r.Stops.Sum(s => s.Riders.Count)} students").FontColor(Colors.Grey.Darken1);
            col.Item().Table(table =>
            {
                table.ColumnsDefinition(c => { c.ConstantColumn(24); c.RelativeColumn(3); c.RelativeColumn(2); c.ConstantColumn(54); c.RelativeColumn(3); c.ConstantColumn(34); });
                table.Header(h =>
                {
                    foreach (var t in new[] { "#", "Student", "Class", "Use", "Parent", "Seen" })
                        h.Cell().Background(Pdf.Primary).Padding(4).Text(t).FontColor(Colors.White).Bold();
                });
                foreach (var s in r.Stops)
                {
                    table.Cell().ColumnSpan(6).Background(Colors.Grey.Lighten3).Padding(4).Text(t =>
                    {
                        t.Span($"{s.Sequence}. {s.Name}").Bold();
                        if (s.Landmark is { Length: > 0 }) t.Span($" ({s.Landmark})");
                        t.Span($"   pickup {s.Pickup:h\\:mm tt} · drop {s.Drop:h\\:mm tt} · {s.Riders.Count} student(s)").FontColor(Colors.Grey.Darken2);
                    });
                    var n = 0;
                    foreach (var x in s.Riders)
                    {
                        n++;
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(n.ToString());
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(x.Student);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(x.Class ?? "");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text(x.Direction);
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text($"{x.Parent} {x.Mobile}");
                        table.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(3).Text("");
                    }
                }
            });
        });
        page.Footer().AlignRight().Text(t => { t.Span("Page "); t.CurrentPageNumber(); t.Span(" of "); t.TotalPages(); });
    })).GeneratePdf();
}
