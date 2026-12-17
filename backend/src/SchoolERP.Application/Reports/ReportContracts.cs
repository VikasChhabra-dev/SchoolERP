using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Reports;

// ---------------- Definitions ----------------

/// <summary>session | class | section | exam | date | month | year | number | choice</summary>
public sealed record ReportFilter(string Key, string Label, string Kind, bool Required = false, string? Default = null, IReadOnlyList<ReportOption>? Options = null);

public sealed record ReportOption(string Value, string Label);

/// <param name="AnyOf">The report is offered to callers with reports.read and at least one of these permissions.</param>
public sealed record ReportDefinition(string Key, string Category, string Title, string Description, IReadOnlyList<ReportFilter> Filters, IReadOnlyList<string> AnyOf);

/// <summary>A report from the catalogue. Implementations are scoped services; run in the caller's school context.</summary>
public interface IReport
{
    ReportDefinition Definition { get; }
    Task<ReportResult> RunAsync(ReportArgs args, CancellationToken ct);
}

// ---------------- Results ----------------

/// <summary>Type: text | number | money | percent | date</summary>
public sealed record ReportColumn(string Key, string Label, string Type, bool Total = false);

/// <summary>Kind: bar | line | stacked. Values are column keys; Label is the column used for the category axis.</summary>
public sealed record ReportChart(string Kind, string Label, IReadOnlyList<string> Values, string? Title = null);

public sealed record ReportKpi(string Label, string Value, string? Hint = null);

public sealed record ReportResult(string Key, string Title, string Subtitle, IReadOnlyList<ReportColumn> Columns, IReadOnlyList<IReadOnlyList<object?>> Rows,
    IReadOnlyList<object?>? Totals, ReportChart? Chart, IReadOnlyList<ReportKpi> Kpis, IReadOnlyList<string> Notes, DateTime GeneratedAt, bool Truncated = false);

/// <summary>Builds the table of a report; sums the columns marked as totals.</summary>
public sealed class ReportTable
{
    public const int MaxRows = 5000;
    private readonly List<ReportColumn> _cols = [];
    private readonly List<IReadOnlyList<object?>> _rows = [];
    private readonly List<ReportKpi> _kpis = [];
    private readonly List<string> _notes = [];
    public int Count => _rows.Count;

    public ReportTable Text(string key, string label) { _cols.Add(new(key, label, "text")); return this; }
    public ReportTable Date(string key, string label) { _cols.Add(new(key, label, "date")); return this; }
    public ReportTable Number(string key, string label, bool total = false) { _cols.Add(new(key, label, "number", total)); return this; }
    public ReportTable Money(string key, string label, bool total = true) { _cols.Add(new(key, label, "money", total)); return this; }
    public ReportTable Percent(string key, string label) { _cols.Add(new(key, label, "percent")); return this; }
    public void Add(params object?[] row) { if (_rows.Count < MaxRows) _rows.Add(row); else Truncated = true; }
    public void Kpi(string label, string value, string? hint = null) => _kpis.Add(new(label, value, hint));
    public void Note(string note) => _notes.Add(note);
    public bool Truncated { get; private set; }

    /// <param name="totals">Overrides for the totals row by column key (e.g. a weighted percentage).</param>
    public ReportResult Build(ReportDefinition def, string subtitle, IClock clock, ReportChart? chart = null, IReadOnlyDictionary<string, object?>? totals = null, bool showTotals = true)
    {
        IReadOnlyList<object?>? t = null;
        if (showTotals && _rows.Count > 0 && (_cols.Any(c => c.Total) || totals is not null))
        {
            t = _cols.Select((c, i) =>
                totals is not null && totals.TryGetValue(c.Key, out var v) ? v
                : i == 0 ? "Total"
                : c.Total ? (object?)_rows.Sum(r => r[i] switch { decimal d => d, int n => n, long l => l, _ => 0m })
                : null).ToList();
            // Whole numbers stay whole in the totals row.
            t = t.Select((v, i) => _cols[i].Type == "number" && v is decimal d && d == Math.Floor(d) ? (object?)(long)d : v).ToList();
        }
        if (Truncated) _notes.Add($"Only the first {MaxRows} rows are shown. Narrow the filters to see the rest.");
        return new ReportResult(def.Key, def.Title, subtitle, _cols, _rows, t, chart, _kpis, _notes, clock.UtcNow, Truncated);
    }
}

public static class R
{
    public static decimal? Pct(decimal part, decimal whole) => whole == 0 ? null : Math.Round(part * 100 / whole, 1);
    private static readonly CultureInfo In = CultureInfo.GetCultureInfo("en-IN");
    public static string Inr(decimal v) => "₹" + v.ToString("#,##0", In);
    public static string Num(decimal v) => v.ToString("#,##0.#", In);
    public static string Name(string first, string? last) => string.IsNullOrWhiteSpace(last) ? first : $"{first} {last}";
    public static string Month(int year, int month) => new DateOnly(year, month, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);
}

// ---------------- Arguments ----------------

/// <summary>Query-string filters of a report run, with typed access.</summary>
public sealed class ReportArgs(IReadOnlyDictionary<string, string?> values)
{
    public IReadOnlyDictionary<string, string?> Values { get; } = values;
    public string? Get(string key) => Values.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    public Guid? Guid(string key) => Get(key) is { } v ? System.Guid.TryParse(v, out var g) ? g : throw new BusinessRuleException($"“{key}” isn't valid.") : null;
    public DateOnly? Date(string key) => Get(key) is { } v ? DateOnly.TryParseExact(v, "yyyy-MM-dd", out var d) ? d : throw new BusinessRuleException($"“{key}” must be a date (yyyy-MM-dd).") : null;
    public int? Int(string key) => Get(key) is { } v ? int.TryParse(v, out var n) ? n : throw new BusinessRuleException($"“{key}” must be a number.") : null;
    public decimal? Decimal(string key) => Get(key) is { } v ? decimal.TryParse(v, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : throw new BusinessRuleException($"“{key}” must be a number.") : null;

    /// <summary>yyyy-MM → (year, month).</summary>
    public (int Year, int Month)? Month(string key)
    {
        if (Get(key) is not { } v) return null;
        return DateOnly.TryParseExact(v + "-01", "yyyy-MM-dd", out var d) ? (d.Year, d.Month) : throw new BusinessRuleException($"“{key}” must be a month (yyyy-MM).");
    }

    public Guid Require(string key, string label) => Guid(key) ?? throw new BusinessRuleException($"Choose the {label}.");

    /// <summary>A date range; defaults to the given range, refused when backwards or longer than a year and a half.</summary>
    public (DateOnly From, DateOnly To) Range(DateOnly defaultFrom, DateOnly defaultTo)
    {
        var from = Date("from") ?? defaultFrom;
        var to = Date("to") ?? defaultTo;
        if (to < from) throw new BusinessRuleException("The end date is before the start date.");
        if (to.DayNumber - from.DayNumber > 550) throw new BusinessRuleException("Choose a range of at most 18 months.");
        return (from, to);
    }
}

/// <summary>Things most reports need: the session asked for (or the current one) and filter lists.</summary>
public sealed class ReportContext(IAppDbContext db)
{
    public async Task<AcademicSession> SessionAsync(ReportArgs args, CancellationToken ct)
    {
        if (args.Guid("sessionId") is { } id)
            return await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Session");
        return await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current academic session.");
    }

    public static ReportFilter SessionFilter => new("sessionId", "Session", "session");
    public static ReportFilter ClassFilter(bool required = false) => new("classId", "Class", "class", required);
    public static ReportFilter SectionFilter => new("sectionId", "Section", "section");
    public static ReportFilter From(string? def = null) => new("from", "From", "date", false, def);
    public static ReportFilter To(string? def = null) => new("to", "To", "date", false, def);
}

// ---------------- Options and saved reports ----------------

public sealed record OptionSection(Guid Id, string Name);
public sealed record OptionClass(Guid Id, string Name, int DisplayOrder, IReadOnlyList<OptionSection> Sections);
public sealed record OptionSession(Guid Id, string Name, bool IsCurrent);
public sealed record OptionExam(Guid Id, string Name, bool Published);
public sealed record ReportOptions(IReadOnlyList<OptionSession> Sessions, Guid? SessionId, IReadOnlyList<OptionClass> Classes, IReadOnlyList<OptionExam> Exams);

public sealed record ReportCatalogItem(string Key, string Category, string Title, string Description, IReadOnlyList<ReportFilter> Filters);

/// <summary>Links on the reports page to reports that live inside their module.</summary>
public sealed record ModuleReportLink(string Category, string Title, string Description, string Href);

public sealed record ReportCatalog(IReadOnlyList<ReportCatalogItem> Reports, IReadOnlyList<ModuleReportLink> ModuleReports, IReadOnlyList<SavedReportView> Saved);

public sealed record SavedReportView(Guid Id, string ReportKey, string ReportTitle, string Name, IReadOnlyDictionary<string, string?> Filters, bool Shared, bool Mine, string? Owner, DateTime CreatedAt);

public sealed record SaveReportRequest(string ReportKey, string Name, IReadOnlyDictionary<string, string?> Filters, bool Shared);

public sealed class SaveReportValidator : AbstractValidator<SaveReportRequest>
{
    public SaveReportValidator()
    {
        RuleFor(x => x.ReportKey).NotEmpty().MaximumLength(60);
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Filters).Must(f => f.Count <= 20 && f.All(kv => kv.Key.Length <= 40 && (kv.Value?.Length ?? 0) <= 100)).WithMessage("Too many or too long filters.");
    }
}
