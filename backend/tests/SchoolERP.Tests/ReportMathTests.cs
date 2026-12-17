using SchoolERP.Application.Common;
using SchoolERP.Application.Reports;
using SchoolERP.Infrastructure.Jobs;
using SchoolERP.Infrastructure.Reports;

namespace SchoolERP.Tests;

public class ReportMathTests
{
    private sealed class FixedClock : IClock { public DateTime UtcNow => new(2026, 12, 11, 6, 0, 0, DateTimeKind.Utc); }
    private static readonly ReportDefinition Def = new("x", "Test", "Test report", "", [], ["reports.read"]);

    [Fact]
    public void Totals_sum_marked_columns_and_take_overrides()
    {
        var t = new ReportTable().Text("name", "Name").Number("n", "Count", true).Money("amt", "Amount").Percent("pct", "Rate");
        t.Add("A", 3, 100.5m, 50m);
        t.Add("B", 2, 49.5m, 100m);
        var r = t.Build(Def, "sub", new FixedClock(), totals: new Dictionary<string, object?> { ["pct"] = 66.7m });
        Assert.Equal(["Total", 5L, 150.0m, 66.7m], r.Totals!);
        Assert.Equal(new DateTime(2026, 12, 11, 6, 0, 0, DateTimeKind.Utc), r.GeneratedAt);
        Assert.Null(new ReportTable().Text("a", "A").Build(Def, "", new FixedClock()).Totals);   // no rows, no totals
        Assert.Null(t.Build(Def, "", new FixedClock(), showTotals: false).Totals);
    }

    [Fact]
    public void Rows_are_capped()
    {
        var t = new ReportTable().Number("n", "N", true);
        for (var i = 0; i < ReportTable.MaxRows + 10; i++) t.Add(1);
        var r = t.Build(Def, "", new FixedClock());
        Assert.Equal(ReportTable.MaxRows, r.Rows.Count);
        Assert.True(r.Truncated);
        Assert.Contains(r.Notes, n => n.Contains("first 5000"));
    }

    [Fact]
    public void Percent_and_formatting_helpers()
    {
        Assert.Null(R.Pct(5, 0));
        Assert.Equal(33.3m, R.Pct(1, 3));
        Assert.Equal("₹12,34,567", R.Inr(1234567));
        Assert.Equal("Dec 2026", R.Month(2026, 12));
        Assert.Equal("Asha", R.Name("Asha", " "));
        Assert.Equal("12,34,567", ReportPdf.Format(1234567m, "money"));
        Assert.Equal("87.5%", ReportPdf.Format(87.5m, "percent"));
        Assert.Equal("05-01-2027", ReportPdf.Format(new DateOnly(2027, 1, 5), "date"));
        Assert.Equal("", ReportPdf.Format(null, "text"));
    }

    [Fact]
    public void Arguments_are_parsed_and_checked()
    {
        var a = new ReportArgs(new Dictionary<string, string?> { ["from"] = "2026-04-01", ["to"] = "2026-06-30", ["month"] = "2026-11", ["n"] = "5", ["bad"] = "x", ["blank"] = " " });
        Assert.Equal(new DateOnly(2026, 4, 1), a.Date("from"));
        Assert.Equal((2026, 11), a.Month("month"));
        Assert.Equal(5, a.Int("n"));
        Assert.Null(a.Get("blank"));
        Assert.Throws<BusinessRuleException>(() => a.Date("bad"));
        Assert.Throws<BusinessRuleException>(() => a.Guid("bad"));
        Assert.Throws<BusinessRuleException>(() => a.Require("missing", "section"));
        Assert.Equal((new DateOnly(2026, 4, 1), new DateOnly(2026, 6, 30)), a.Range(new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 2)));
        Assert.Throws<BusinessRuleException>(() => new ReportArgs(new Dictionary<string, string?> { ["from"] = "2026-05-01", ["to"] = "2026-04-01" }).Range(default, default));
        Assert.Throws<BusinessRuleException>(() => new ReportArgs(new Dictionary<string, string?> { ["from"] = "2024-01-01", ["to"] = "2026-04-01" }).Range(default, default));
        var empty = new ReportArgs(new Dictionary<string, string?>());
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1)), empty.Range(new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 1)));
    }

    [Fact]
    public void Week_marker_uses_iso_weeks()
    {
        Assert.Equal("2026-W50", ReportDigestJob.WeekMarker(new DateOnly(2026, 12, 7)));
        Assert.Equal("2026-W53", ReportDigestJob.WeekMarker(new DateOnly(2027, 1, 1)));
    }
}
