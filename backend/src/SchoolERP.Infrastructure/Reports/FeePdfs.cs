using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Fees;
using SchoolERP.Application.Payroll;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Reports;

internal static class Pdf
{
    public const string Primary = "#1D4ED8";

    public static void ApplyLicense(Microsoft.Extensions.Configuration.IConfiguration config) =>
        QuestPDF.Settings.License = string.Equals(config["QuestPDF:License"], "Professional", StringComparison.OrdinalIgnoreCase) ? LicenseType.Professional
            : string.Equals(config["QuestPDF:License"], "Enterprise", StringComparison.OrdinalIgnoreCase) ? LicenseType.Enterprise : LicenseType.Community;

    public static string Money(decimal v) => v.ToString("#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("en-IN"));

    public static void Header(IContainer c, SchoolHeader school, string title) => c.Column(col =>
    {
        col.Item().Row(row =>
        {
            if (school.Logo is { Length: > 0 }) row.ConstantItem(46).Height(46).Image(school.Logo).FitArea();
            row.RelativeItem().PaddingLeft(school.Logo is { Length: > 0 } ? 8 : 0).Column(h =>
            {
                h.Item().Text(school.Name).FontSize(15).Bold().FontColor(Primary);
                h.Item().Text(school.Address).FontSize(8);
                h.Item().Text($"{school.Phone} · {school.Email}").FontSize(8);
            });
        });
        col.Item().PaddingTop(6).Background(Primary).Padding(5).AlignCenter().Text(title).FontColor(Colors.White).Bold().FontSize(10.5f);
    });

    public static void Watermark(IContainer c, string text, string colour) =>
        c.AlignCenter().AlignMiddle().Rotate(-30).Text(text).FontSize(54).Bold().FontColor(colour);
}

/// <summary>A5 fee receipt from the frozen snapshot, so a reprint always matches the original.</summary>
public sealed class FeeReceiptPdf : IFeeReceiptPdf
{
    public FeeReceiptPdf(Microsoft.Extensions.Configuration.IConfiguration config) => Pdf.ApplyLicense(config);

    public byte[] Render(ReceiptSnapshot r, SchoolHeader school, bool cancelled, string? cancellationReason, bool duplicate) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A5);
        page.Margin(22);
        page.DefaultTextStyle(t => t.FontSize(9).FontColor(Colors.Grey.Darken4));
        if (cancelled) page.Foreground().Element(c => Pdf.Watermark(c, "CANCELLED", "#DC262655"));
        else if (duplicate) page.Foreground().Element(c => Pdf.Watermark(c, "DUPLICATE", "#64748B40"));
        page.Header().Element(c => Pdf.Header(c, school, "FEE RECEIPT"));
        page.Content().PaddingTop(8).Column(col =>
        {
            col.Spacing(8);
            col.Item().Row(row =>
            {
                row.RelativeItem().Text(t => { t.Span("Receipt no. ").FontColor(Colors.Grey.Darken1); t.Span(r.ReceiptNumber).Bold(); });
                row.RelativeItem().AlignRight().Text(t => { t.Span("Date ").FontColor(Colors.Grey.Darken1); t.Span(r.IssuedLocal).SemiBold(); });
            });
            col.Item().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(6).Table(t =>
            {
                t.ColumnsDefinition(d => { d.RelativeColumn(1); d.RelativeColumn(2); d.RelativeColumn(1); d.RelativeColumn(1.4f); });
                void Cell(string l, string? v) { t.Cell().PaddingVertical(1.5f).Text(l).FontColor(Colors.Grey.Darken1); t.Cell().PaddingVertical(1.5f).Text(v ?? "—").SemiBold(); }
                Cell("Student", r.StudentName); Cell("Adm. no.", r.AdmissionNumber);
                Cell("Class", r.ClassName is null ? null : $"{r.ClassName} {r.SectionName}"); Cell("Roll no.", r.RollNumber?.ToString());
                Cell("Father", r.FatherName); Cell("Session", r.SessionName);
            });
            col.Item().Table(t =>
            {
                t.ColumnsDefinition(d => { d.ConstantColumn(22); d.RelativeColumn(); d.ConstantColumn(80); });
                t.Header(h =>
                {
                    foreach (var x in new[] { "#", "Particulars", "Amount (₹)" })
                        h.Cell().Background(Colors.Grey.Lighten3).Padding(4).AlignLeft().Text(x).Bold();
                });
                var i = 1;
                foreach (var l in r.Lines)
                {
                    t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text($"{i++}");
                    t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).Text(l.Description);
                    t.Cell().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).Padding(4).AlignRight().Text(Pdf.Money(l.Amount));
                }
                t.Cell().ColumnSpan(2).Padding(4).AlignRight().Text("Total received").Bold();
                t.Cell().Padding(4).AlignRight().Text(Pdf.Money(r.Amount)).Bold();
            });
            col.Item().Text(r.AmountInWords).Italic();
            col.Item().Row(row =>
            {
                row.RelativeItem().Text(t =>
                {
                    t.Span("Paid by ").FontColor(Colors.Grey.Darken1);
                    t.Span(ModeName(r.Mode)).SemiBold();
                    if (r.InstrumentNumber is not null) t.Span($" · Ref {r.InstrumentNumber}");
                    if (r.BankName is not null) t.Span($" · {r.BankName}");
                });
                row.RelativeItem().AlignRight().Text(t => { t.Span("Balance due after this payment ").FontColor(Colors.Grey.Darken1); t.Span($"₹{Pdf.Money(r.BalanceAfter)}").Bold(); });
            });
            if (r.Mode == PaymentMode.Cheque) col.Item().Text("Cheque payments are subject to realisation.").FontSize(8).FontColor(Colors.Grey.Darken1);
            if (r.Remarks is not null) col.Item().Text($"Remarks: {r.Remarks}").FontSize(8.5f);
            if (cancelled) col.Item().Background("#FEE2E2").Padding(5).Text($"This receipt was cancelled. Reason: {cancellationReason}").FontColor("#991B1B").SemiBold();
        });
        page.Footer().Column(f =>
        {
            f.Item().PaddingTop(16).Row(row =>
            {
                row.RelativeItem().Text($"Received by: {r.CollectedBy ?? "—"}").FontSize(8.5f);
                row.RelativeItem().AlignRight().Text("Authorised signatory").FontSize(8.5f);
            });
            f.Item().PaddingTop(6).AlignCenter().Text("Computer-generated receipt · SchoolERP").FontSize(7).FontColor(Colors.Grey.Medium);
        });
    })).GeneratePdf();

    private static string ModeName(PaymentMode m) => m switch
    {
        PaymentMode.BankTransfer => "Bank transfer", PaymentMode.Upi => "UPI", PaymentMode.CreditCard => "Credit card", PaymentMode.DebitCard => "Debit card",
        PaymentMode.NetBanking => "Net banking", _ => m.ToString()
    };
}

/// <summary>A4 payslip from the frozen salary row.</summary>
public sealed class PayslipPdf : IPayslipPdf
{
    public PayslipPdf(Microsoft.Extensions.Configuration.IConfiguration config) => Pdf.ApplyLicense(config);

    public byte[] Render(PayslipView s, SchoolHeader school) => Document.Create(doc => doc.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(30);
        page.DefaultTextStyle(t => t.FontSize(9.5f).FontColor(Colors.Grey.Darken4));
        if (s.IsReversed) page.Foreground().Element(c => Pdf.Watermark(c, "SUPERSEDED", "#DC262640"));
        var month = new DateOnly(s.Year, s.Month, 1).ToString("MMMM yyyy");
        page.Header().Element(c => Pdf.Header(c, school, $"PAYSLIP · {month.ToUpperInvariant()}{(s.IsCorrection ? " · REVISED" : "")}"));
        page.Content().PaddingTop(10).Column(col =>
        {
            col.Spacing(10);
            col.Item().Border(0.5f).BorderColor(Colors.Grey.Lighten1).Padding(8).Table(t =>
            {
                t.ColumnsDefinition(d => { d.RelativeColumn(1.2f); d.RelativeColumn(2); d.RelativeColumn(1.2f); d.RelativeColumn(2); });
                void Cell(string l, string? v) { t.Cell().PaddingVertical(2).Text(l).FontColor(Colors.Grey.Darken1); t.Cell().PaddingVertical(2).Text(v ?? "—").SemiBold(); }
                Cell("Employee", s.EmployeeName); Cell("Code", s.EmployeeCode);
                Cell("Designation", s.Designation); Cell("Category", s.EmployeeType.ToString());
                Cell("Days in month", s.DaysInMonth.ToString()); Cell("Payable days", s.PayableDays.ToString("0.#"));
                Cell("Loss of pay days", s.LopDays.ToString("0.#")); Cell("Paid on", s.PaidOn?.ToString("dd MMM yyyy") ?? "Not paid yet");
            });
            col.Item().Row(row =>
            {
                void Side(IContainer c, string title, SalaryComponentKind kind, decimal total) => c.Border(0.5f).BorderColor(Colors.Grey.Lighten1).Column(x =>
                {
                    x.Item().Background(Colors.Grey.Lighten3).Padding(5).Text(title).Bold();
                    foreach (var l in s.Lines.Where(l => l.Kind == kind))
                        x.Item().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten3).Padding(5).Row(r => { r.RelativeItem().Text(l.Label); r.ConstantItem(90).AlignRight().Text(Pdf.Money(l.Amount)); });
                    x.Item().Padding(5).Row(r => { r.RelativeItem().Text($"Total {title.ToLowerInvariant()}").Bold(); r.ConstantItem(90).AlignRight().Text(Pdf.Money(total)).Bold(); });
                });
                row.RelativeItem().Element(c => Side(c, "Earnings", SalaryComponentKind.Earning, s.GrossEarnings));
                row.ConstantItem(12);
                row.RelativeItem().Element(c => Side(c, "Deductions", SalaryComponentKind.Deduction, s.Deductions));
            });
            col.Item().Background("#EFF6FF").Padding(10).Row(r =>
            {
                r.RelativeItem().Column(x => { x.Item().Text("Net pay").FontSize(11).Bold(); x.Item().Text(s.NetInWords).Italic().FontSize(8.5f); });
                r.ConstantItem(140).AlignRight().AlignMiddle().Text($"₹{Pdf.Money(s.NetPay)}").FontSize(16).Bold().FontColor(Pdf.Primary);
            });
            if (s.LopDays > 0) col.Item().Text($"Loss of pay for {s.LopDays:0.#} day(s): ₹{Pdf.Money(s.LopAmount)} less than the full month.").FontSize(8.5f).FontColor(Colors.Grey.Darken1);
            if (s.PaymentReference is not null) col.Item().Text($"Payment reference: {s.PaymentReference}").FontSize(8.5f);
        });
        page.Footer().AlignCenter().Text("Computer-generated payslip; no signature required · SchoolERP").FontSize(7.5f).FontColor(Colors.Grey.Medium);
    })).GeneratePdf();
}
