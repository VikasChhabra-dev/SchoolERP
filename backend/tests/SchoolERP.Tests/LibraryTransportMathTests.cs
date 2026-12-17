using SchoolERP.Application.Library;
using SchoolERP.Application.Transport;

namespace SchoolERP.Tests;

public class LibraryMathTests
{
    [Fact]
    public void Due_date_skips_closed_days()
    {
        var sundays = (DateOnly d) => d.DayOfWeek == DayOfWeek.Sunday;
        Assert.Equal(new DateOnly(2026, 12, 23), LibraryMath.DueDate(new DateOnly(2026, 12, 9), 14, sundays));      // Wed → Wed
        Assert.Equal(new DateOnly(2026, 12, 14), LibraryMath.DueDate(new DateOnly(2026, 12, 6), 7, sundays));       // lands on Sunday → Monday
        var holiday = new DateOnly(2026, 12, 25);
        Assert.Equal(new DateOnly(2026, 12, 26), LibraryMath.DueDate(new DateOnly(2026, 12, 11), 14, d => d == holiday || sundays(d)));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1, 0, 1)]
    [InlineData(5, 2, 3)]
    [InlineData(-3, 0, 0)]
    public void Days_late_after_grace(int daysAfterDue, int grace, int expected) =>
        Assert.Equal(expected, LibraryMath.DaysLate(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1).AddDays(daysAfterDue), grace));

    [Fact]
    public void Fines_are_capped_and_include_replacement_and_damage()
    {
        Assert.Equal(10m, LibraryMath.LateFine(5, 2, 100));
        Assert.Equal(100m, LibraryMath.LateFine(80, 2, 100));
        Assert.Equal(160m, LibraryMath.LateFine(80, 2, 0));     // no cap
        Assert.Equal(0m, LibraryMath.LateFine(0, 2, 100));
        Assert.Equal(305m, LibraryMath.TotalCharge(10, true, 295, 0));
        Assert.Equal(60m, LibraryMath.TotalCharge(10, false, 295, 50));
        Assert.Equal(10m, LibraryMath.TotalCharge(10, true, null, -5));
    }

    [Fact]
    public void Accession_numbers_continue_from_the_highest()
    {
        Assert.Equal("ACC00001", LibraryMath.NextAccession("ACC", []));
        Assert.Equal("ACC00042", LibraryMath.NextAccession("ACC", ["ACC00041", "ACC00007", "LIB99999", "ACCX"]));
        Assert.Equal("B/101", LibraryMath.NextAccession("B/", ["B/100"], 3));
    }

    [Theory]
    [InlineData("9788173711466", true)]
    [InlineData("978-81-7371-146-6", true)]
    [InlineData("9788173711467", false)]
    [InlineData("0-306-40615-2", true)]
    [InlineData("080442957X", true)]
    [InlineData("12345", false)]
    public void Isbn_check_digits(string isbn, bool valid) => Assert.Equal(valid, LibraryMath.IsValidIsbn(isbn));
}

public class TransportMathTests
{
    private static readonly DateOnly Start = new(2026, 4, 1), End = new(2027, 3, 31);
    private static readonly DateOnly[] Dues = [new(2026, 4, 10), new(2026, 7, 10), new(2026, 10, 10), new(2027, 1, 10)];

    [Fact]
    public void A_full_year_at_one_stop_is_charged_every_month_but_the_skipped_ones()
    {
        var months = TransportMath.ChargedMonths(Start, End, [new TransportMath.Use(Start, null, 1200)], [6]);
        Assert.Equal(11, months.Count);
        Assert.DoesNotContain(months, m => m.Month.Month == 6);
        Assert.Equal([2400m, 3600m, 3600m, 3600m], TransportMath.ByInstallment(months, Dues));
    }

    [Fact]
    public void Joining_and_leaving_follow_the_15th_rule_and_a_change_of_stop_changes_the_fee()
    {
        // Joins 14 Aug (August charged), moves to a dearer stop from 16 Nov (November still at the old fee), stops 10 Feb (February not charged).
        var uses = new[] { new TransportMath.Use(new(2026, 8, 14), new(2026, 11, 15), 1000), new TransportMath.Use(new(2026, 11, 16), new(2027, 2, 10), 1500) };
        var months = TransportMath.ChargedMonths(Start, End, uses, []);
        Assert.Equal(["2026-08", "2026-09", "2026-10", "2026-11", "2026-12", "2027-01"], months.Select(m => m.Month.ToString("yyyy-MM")));
        Assert.Equal(1000m, months.Single(m => m.Month.Month == 11).Fee);
        Assert.Equal(1500m, months.Single(m => m.Month.Month == 12).Fee);
        Assert.Equal([0m, 2000m, 3500m, 1500m], TransportMath.ByInstallment(months, Dues));   // Q3 = Oct, Nov at 1000 + Dec at 1500
    }

    [Fact]
    public void Months_before_the_first_due_date_go_to_the_first_installment()
    {
        var months = TransportMath.ChargedMonths(Start, End, [new TransportMath.Use(Start, null, 800)], []);
        Assert.Equal([7200m, 2400m], TransportMath.ByInstallment(months, [new DateOnly(2026, 6, 20), new DateOnly(2026, 12, 20)]));   // Apr–Dec (the 15th is before 20 Dec), then Jan–Mar
        Assert.Empty(TransportMath.ChargedMonths(Start, End, [new TransportMath.Use(new(2026, 5, 20), new(2026, 6, 10), 800)], []));
    }

    [Fact]
    public void Distances_etas_and_nearest_stop()
    {
        var d = TransportMath.DistanceMeters(30.6430, 76.8180, 30.6553, 76.8261);
        Assert.InRange(d, 1500, 1650);
        Assert.Equal(4, TransportMath.EtaMinutes(1600, 30));
        Assert.Equal(7, TransportMath.EtaMinutes(1600, 8));      // slow traffic floor of 15 km/h
        Assert.Null(TransportMath.EtaMinutes(1600, 0));
        Assert.Equal(1, TransportMath.NearestStop(30.6550, 76.8250, [(30.6688, 76.8478), (30.6553, 76.8261), (30.6497, 76.8216)]));
        Assert.Equal(-3, TransportMath.DaysLeft(new DateOnly(2026, 12, 6), new DateOnly(2026, 12, 9)));
        Assert.Null(TransportMath.DaysLeft(null, new DateOnly(2026, 12, 9)));
    }

    [Fact]
    public void Registration_numbers_are_normalised_and_device_keys_hashed()
    {
        Assert.Equal("PB 65 AB 1234", FleetService.Normalise("pb65ab1234"));
        Assert.Equal("PB 70 C 9081", FleetService.Normalise("PB-70-C-9081"));
        var key = TransportDocs.NewKey();
        Assert.Equal(48, key.Length);
        Assert.True(TransportDocs.KeyMatches(key, TransportDocs.Hash(key)));
        Assert.False(TransportDocs.KeyMatches(key + "x", TransportDocs.Hash(key)));
        Assert.False(TransportDocs.KeyMatches(key, null));
    }

    [Fact]
    public void Simulated_path_runs_through_every_stop()
    {
        var stops = new[] { (30.6688, 76.8478), (30.6553, 76.8261), (30.6430, 76.8180) };
        var path = TransportLiveService.SimulatedPath(stops);
        Assert.True(path.Count > 10);
        Assert.Equal(stops[0], path[0]);
        Assert.Equal(stops[^1], path[^1]);
        Assert.Contains(stops[1], path);
    }
}
