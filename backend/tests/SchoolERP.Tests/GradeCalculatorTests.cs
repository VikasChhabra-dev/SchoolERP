using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;

namespace SchoolERP.Tests;

public class GradeCalculatorTests
{
    private static readonly IReadOnlyList<GradeBand> Cbse = GradePresets.All.Single(p => p.Key == "cbse-8-point").Bands;

    [Theory]
    [InlineData(100, "A1")]
    [InlineData(91, "A1")]
    [InlineData(90.99, "A2")]
    [InlineData(81, "A2")]
    [InlineData(60.5, "C1")]
    [InlineData(33, "D")]
    [InlineData(32.99, "E")]
    [InlineData(0, "E")]
    public void Cbse_boundaries(decimal percent, string expected) =>
        Assert.Equal(expected, GradeCalculator.Grade(percent, Cbse).Grade);

    [Fact]
    public void Out_of_range_scores_are_clamped_and_fail_flag_is_reported()
    {
        Assert.Equal("A1", GradeCalculator.Grade(105, Cbse).Grade);
        var fail = GradeCalculator.Grade(-3, Cbse);
        Assert.Equal("E", fail.Grade);
        Assert.True(fail.IsFail);
        Assert.Equal(10, GradeCalculator.Grade(95, Cbse).GradePoint);
    }

    [Fact]
    public void Percentage_rounds_half_away_from_zero_and_handles_zero_max()
    {
        Assert.Equal(66.67m, GradeCalculator.Percentage(2, 3));
        Assert.Equal(0m, GradeCalculator.Percentage(10, 0));
        Assert.Equal(82.5m, GradeCalculator.Percentage(66, 80));
    }

    [Fact]
    public void Ranges_are_derived_from_band_minimums()
    {
        var ranges = GradeCalculator.WithRanges(Cbse);
        Assert.Equal(("A1", 100m), (ranges[0].Band.Grade, ranges[0].MaxPercent));
        Assert.Equal(("A2", 90.99m), (ranges[1].Band.Grade, ranges[1].MaxPercent));
        Assert.Equal(("E", 32.99m), (ranges[^1].Band.Grade, ranges[^1].MaxPercent));
    }

    [Fact]
    public void Empty_scale_is_rejected() =>
        Assert.Throws<BusinessRuleException>(() => GradeCalculator.Grade(50, []));

    [Fact]
    public void Every_preset_covers_zero_and_has_unique_starts()
    {
        foreach (var p in GradePresets.All)
        {
            Assert.Contains(p.Bands, b => b.MinPercent == 0);
            Assert.Equal(p.Bands.Count, p.Bands.Select(b => b.MinPercent).Distinct().Count());
        }
    }
}
