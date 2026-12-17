using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Payments;

/// <summary>
/// Imports a gateway settlement report (CSV or Excel, as downloaded from the Razorpay or Cashfree dashboard) and matches each
/// row to the school's records by gateway payment id (or refund id): Matched when the amounts agree, Mismatch when they
/// don't, Unmatched when the school has no such payment. Columns are found by their header names (common aliases of both
/// gateways are recognised), so a report with extra columns still imports.
/// </summary>
public sealed class ReconciliationService(IAppDbContext db, ICurrentUser caller, ISpreadsheet sheets, IClock clock)
{
    private static readonly string[] IdCols = ["entity_id", "payment_id", "razorpay_payment_id", "cf_payment_id", "transaction_id", "refund_id", "cf_refund_id", "id"];
    private static readonly string[] TypeCols = ["type", "entity_type", "transaction_type", "event_type"];
    private static readonly string[] AmountCols = ["amount", "payment_amount", "transaction_amount", "order_amount", "refund_amount", "debit", "credit"];
    private static readonly string[] FeeCols = ["fee", "fees", "service_charge", "pg_service_charge", "commission"];
    private static readonly string[] TaxCols = ["tax", "service_tax", "gst", "pg_service_tax"];
    private static readonly string[] SettlementCols = ["settlement_id", "settlement_utr", "utr", "cf_settlement_id"];
    private static readonly string[] DateCols = ["settled_at", "settlement_date", "settled_on", "created_at", "transaction_date", "date"];

    private void Require()
    {
        if (!caller.HasPermission(PermissionCatalog.Codes.FinanceReports)) throw new ForbiddenException("Reconciliation needs the finance reports permission.");
    }

    public async Task<ReconImportResult> ImportAsync(PaymentGateway gateway, string fileName, Stream content, bool amountsInPaise, CancellationToken ct)
    {
        Require();
        if (!GatewayConfigService.Supported.Contains(gateway)) throw new BusinessRuleException("Choose Razorpay or Cashfree.");
        var rows = fileName.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase) ? ReadXlsx(content) : fileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase)
            ? await ReadCsvAsync(content, ct) : throw new BusinessRuleException("Upload the settlement report as .csv or .xlsx.");
        if (rows.Count == 0) throw new BusinessRuleException("The file has no rows.");
        if (rows.Count > 20000) throw new BusinessRuleException("At most 20,000 rows per file.");
        string? Col(Dictionary<string, string> r, string[] names) => names.Select(n => r.GetValueOrDefault(n)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();
        if (Col(rows[0], IdCols) is null) throw new BusinessRuleException("Couldn't find a payment id column (entity_id, payment_id or cf_payment_id).");

        var import = new ReconciliationImport { Gateway = gateway, FileName = fileName.Length > 200 ? fileName[..200] : fileName, Rows = rows.Count, ImportedBy = caller.UserId ?? Guid.Empty };
        db.ReconciliationImports.Add(import);
        var problems = new List<string>();
        var existing = await db.BankReconciliations.Where(r => r.Gateway == gateway).ToListAsync(ct);
        var txns = await db.PaymentTransactions.AsNoTracking().Where(t => t.Gateway == gateway && t.GatewayPaymentId != null)
            .Select(t => new { t.GatewayPaymentId, t.FeePaymentId, t.CapturedAmount, t.Amount }).ToListAsync(ct);
        var refunds = await db.FeeRefunds.AsNoTracking().Where(r => r.GatewayRefundId != null).Select(r => new { r.GatewayRefundId, r.Amount, r.FeePaymentId }).ToListAsync(ct);
        var n = 0;
        foreach (var r in rows)
        {
            n++;
            var id = Col(r, IdCols);
            if (string.IsNullOrEmpty(id)) { import.Skipped++; continue; }
            var type = (Col(r, TypeCols) ?? "payment").ToLowerInvariant();
            if (type.Contains("refund")) type = "refund";
            else if (type is "payment" or "settlement" or "order" || type.Contains("payment") || type.Contains("success")) type = "payment";
            else { import.Skipped++; continue; }   // adjustments, transfers, etc.
            if (!TryAmount(Col(r, AmountCols), out var amount)) { problems.Add($"Row {n + 1}: no amount."); import.Skipped++; continue; }
            TryAmount(Col(r, FeeCols), out var fee); TryAmount(Col(r, TaxCols), out var tax);
            if (amountsInPaise) { amount /= 100; fee /= 100; tax /= 100; }
            amount = Math.Abs(amount);
            var date = TryDate(Col(r, DateCols)) ?? DateOnly.FromDateTime(clock.UtcNow);

            var row = existing.FirstOrDefault(x => x.GatewayPaymentId == id && x.EntryType == type);
            if (row is { Status: ReconciliationStatus.Resolved }) { import.Skipped++; continue; }
            if (row is null) { row = new BankReconciliation { Gateway = gateway, GatewayPaymentId = id.Length > 80 ? id[..80] : id, EntryType = type }; db.BankReconciliations.Add(row); existing.Add(row); }
            row.SettlementDate = date; row.SettlementId = Col(r, SettlementCols); row.GatewayAmount = amount; row.GatewayFee = fee; row.GatewayTax = tax; row.ImportId = import.Id;
            if (type == "payment")
            {
                var t = txns.FirstOrDefault(x => x.GatewayPaymentId == id);
                row.FeePaymentId = t?.FeePaymentId;
                row.SchoolRecordedAmount = t is null ? null : t.CapturedAmount ?? t.Amount;
            }
            else
            {
                var f = refunds.FirstOrDefault(x => x.GatewayRefundId == id);
                row.FeePaymentId = f?.FeePaymentId;
                row.SchoolRecordedAmount = f?.Amount;
            }
            row.Status = row.SchoolRecordedAmount is null ? ReconciliationStatus.Unmatched
                : row.SchoolRecordedAmount == amount ? ReconciliationStatus.Matched : ReconciliationStatus.Mismatch;
            row.Notes = row.Status switch
            {
                ReconciliationStatus.Unmatched => type == "payment" ? "The school has no online payment with this id." : "The school has no refund with this id.",
                ReconciliationStatus.Mismatch => $"Gateway ₹{amount:#,##0.##}, school ₹{row.SchoolRecordedAmount:#,##0.##}.",
                _ => null
            };
            switch (row.Status) { case ReconciliationStatus.Matched: import.Matched++; break; case ReconciliationStatus.Mismatch: import.Mismatched++; break; default: import.Unmatched++; break; }
        }
        await db.SaveChangesAsync(ct);
        return new ReconImportResult(import.Id, import.Rows, import.Matched, import.Mismatched, import.Unmatched, import.Skipped, problems.Take(20).ToList());
    }

    private static bool TryAmount(string? s, out decimal v)
    {
        v = 0;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Replace("₹", "").Replace(",", "").Replace("INR", "").Trim();
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out v);
    }

    private static DateOnly? TryDate(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        if (long.TryParse(s, out var unix) && unix > 1_000_000_000) return DateOnly.FromDateTime(DateTimeOffset.FromUnixTimeSeconds(unix > 10_000_000_000 ? unix / 1000 : unix).UtcDateTime);
        string[] formats = ["yyyy-MM-dd", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss", "dd/MM/yyyy", "dd-MM-yyyy", "dd/MM/yyyy HH:mm:ss", "dd-MM-yyyy HH:mm:ss", "MM/dd/yyyy"];
        if (DateTime.TryParseExact(s.Trim(), formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out var d)) return DateOnly.FromDateTime(d);
        return DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d) ? DateOnly.FromDateTime(d) : null;
    }

    private static string Norm(string h) => new string(h.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray()).Trim('_');

    private List<Dictionary<string, string>> ReadXlsx(Stream content) =>
        sheets.Read(content, 20001).Select(r => r.Cells.ToDictionary(kv => Norm(kv.Key), kv => kv.Value)).ToList();

    private static async Task<List<Dictionary<string, string>>> ReadCsvAsync(Stream content, CancellationToken ct)
    {
        using var reader = new StreamReader(content);
        var text = await reader.ReadToEndAsync(ct);
        var lines = ParseCsv(text);
        if (lines.Count < 2) return [];
        var headers = lines[0].Select(Norm).ToList();
        return lines.Skip(1).Where(l => l.Any(c => !string.IsNullOrWhiteSpace(c)))
            .Select(l => headers.Select((h, i) => (h, v: i < l.Count ? l[i] : "")).GroupBy(x => x.h).ToDictionary(g => g.Key, g => g.First().v)).ToList();
    }

    /// <summary>RFC 4180 CSV: quoted fields, doubled quotes, commas and newlines inside quotes.</summary>
    public static List<List<string>> ParseCsv(string text)
    {
        var rows = new List<List<string>>(); var row = new List<string>(); var field = new System.Text.StringBuilder(); var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else field.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(field.ToString()); field.Clear(); }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(field.ToString()); field.Clear(); rows.Add(row); row = [];
            }
            else field.Append(c);
        }
        if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row); }
        return rows;
    }

    public async Task<PagedResult<ReconRow>> ListAsync(ReconciliationStatus? status, int page, int pageSize, CancellationToken ct)
    {
        Require();
        var q = db.BankReconciliations.AsNoTracking().AsQueryable();
        if (status is { } s) q = q.Where(r => r.Status == s);
        var total = await q.CountAsync(ct);
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 200);
        var rows = await q.OrderBy(r => r.Status == ReconciliationStatus.Matched).ThenByDescending(r => r.SettlementDate).Skip((page - 1) * pageSize).Take(pageSize).Select(r => new
        {
            r, Receipt = db.FeeReceipts.Where(x => x.FeePaymentId == r.FeePaymentId).Select(x => x.ReceiptNumber).FirstOrDefault(),
            Student = db.FeePayments.Where(p => p.Id == r.FeePaymentId).Select(p => db.Students.Where(s => s.Id == p.StudentId).Select(s => s.FirstName + " " + (s.LastName ?? "")).FirstOrDefault()).FirstOrDefault(),
            By = db.Users.Where(u => u.Id == r.ResolvedBy).Select(u => u.FullName).FirstOrDefault()
        }).ToListAsync(ct);
        return new PagedResult<ReconRow>(rows.Select(x => new ReconRow(x.r.Id, x.r.Gateway, x.r.EntryType, x.r.SettlementDate, x.r.SettlementId, x.r.GatewayPaymentId, x.r.GatewayAmount,
            x.r.GatewayFee, x.r.GatewayTax, x.r.SchoolRecordedAmount, x.Receipt, x.Student?.Trim(), x.r.Status, x.r.Notes, x.By, x.r.ResolvedAt)).ToList(), page, pageSize, total);
    }

    public async Task<ReconSummary> SummaryAsync(CancellationToken ct)
    {
        Require();
        var all = await db.BankReconciliations.AsNoTracking().Select(r => new { r.Status, r.EntryType, r.GatewayAmount, r.GatewayFee, r.GatewayTax }).ToListAsync(ct);
        var cut = clock.UtcNow.AddDays(-3);
        var awaiting = await db.PaymentTransactions.AsNoTracking()
            .Where(t => t.Status == PaymentStatus.Success && t.VerifiedAt < cut && !db.BankReconciliations.Any(r => r.Gateway == t.Gateway && r.GatewayPaymentId == t.GatewayPaymentId && r.EntryType == "payment"))
            .OrderBy(t => t.VerifiedAt).Take(100)
            .Select(t => new AwaitingSettlement(t.Id, t.VerifiedAt!.Value, t.GatewayPaymentId!, t.Gateway, t.CapturedAmount ?? t.Amount,
                db.FeeReceipts.Where(r => r.Id == t.ReceiptId).Select(r => r.ReceiptNumber).FirstOrDefault(),
                db.Students.Where(s => s.Id == t.StudentId).Select(s => s.FirstName + " " + (s.LastName ?? "")).First())).ToListAsync(ct);
        var imports = await db.ReconciliationImports.AsNoTracking().OrderByDescending(i => i.CreatedAt).Take(10)
            .Select(i => new ImportView(i.Id, i.CreatedAt, i.Gateway, i.FileName, i.Rows, i.Matched, i.Mismatched, i.Unmatched, db.Users.Where(u => u.Id == i.ImportedBy).Select(u => u.FullName).FirstOrDefault()))
            .ToListAsync(ct);
        var payments = all.Where(r => r.EntryType == "payment").ToList();
        return new ReconSummary(all.Count(r => r.Status == ReconciliationStatus.Matched), all.Count(r => r.Status == ReconciliationStatus.Mismatch),
            all.Count(r => r.Status == ReconciliationStatus.Unmatched), all.Count(r => r.Status == ReconciliationStatus.Resolved),
            payments.Sum(r => r.GatewayAmount) - all.Where(r => r.EntryType == "refund").Sum(r => r.GatewayAmount), all.Sum(r => r.GatewayFee), all.Sum(r => r.GatewayTax),
            awaiting.Select(a => a with { StudentName = a.StudentName.Trim() }).ToList(), imports);
    }

    public async Task<ReconRow> ResolveAsync(Guid id, string note, CancellationToken ct)
    {
        Require();
        if (string.IsNullOrWhiteSpace(note) || note.Length > 300) throw new BusinessRuleException("Write what was done (up to 300 characters).");
        var r = await db.BankReconciliations.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Row");
        if (r.Status == ReconciliationStatus.Matched) throw new BusinessRuleException("This row already matches.");
        r.Status = ReconciliationStatus.Resolved; r.ResolvedBy = caller.UserId; r.ResolvedAt = clock.UtcNow;
        r.Notes = $"{r.Notes} Resolved: {note.Trim()}".Trim();
        if (r.Notes.Length > 300) r.Notes = r.Notes[..300];
        await db.SaveChangesAsync(ct);
        return (await ListAsync(null, 1, 200, ct)).Items.First(x => x.Id == id);
    }
}
