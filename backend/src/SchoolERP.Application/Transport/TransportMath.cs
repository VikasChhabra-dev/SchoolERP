namespace SchoolERP.Application.Transport;

/// <summary>Pure transport rules: which months are charged, which installment pays for them, distances and ETAs.</summary>
public static class TransportMath
{
    public sealed record Use(DateOnly From, DateOnly? To, decimal MonthlyFee);

    /// <summary>
    /// Months of the session charged for transport, with the fee for each. A month is charged when the student uses
    /// transport on its 15th (so joining by the 15th pays that month, leaving before it doesn't). Months in
    /// <paramref name="skipMonths"/> (e.g. June, summer break) are never charged.
    /// </summary>
    public static IReadOnlyList<(DateOnly Month, decimal Fee)> ChargedMonths(DateOnly sessionStart, DateOnly sessionEnd, IReadOnlyList<Use> uses, IReadOnlyCollection<int> skipMonths)
    {
        var result = new List<(DateOnly, decimal)>();
        for (var m = new DateOnly(sessionStart.Year, sessionStart.Month, 1); m <= sessionEnd; m = m.AddMonths(1))
        {
            if (skipMonths.Contains(m.Month)) continue;
            var mid = new DateOnly(m.Year, m.Month, 15);
            if (mid < sessionStart || mid > sessionEnd) continue;
            var use = uses.Where(u => u.From <= mid && (u.To is null || u.To >= mid)).OrderByDescending(u => u.From).FirstOrDefault();
            if (use is not null && use.MonthlyFee > 0) result.Add((m, use.MonthlyFee));
        }
        return result;
    }

    /// <summary>
    /// Totals per installment: a month belongs to the last installment due on or before its 15th (months before the first
    /// due date go to the first installment).
    /// </summary>
    public static decimal[] ByInstallment(IReadOnlyList<(DateOnly Month, decimal Fee)> months, IReadOnlyList<DateOnly> dueDates)
    {
        var totals = new decimal[dueDates.Count];
        if (dueDates.Count == 0) return totals;
        foreach (var (month, fee) in months)
        {
            var mid = new DateOnly(month.Year, month.Month, 15);
            var idx = 0;
            for (var i = 0; i < dueDates.Count; i++) if (dueDates[i] <= mid) idx = i;
            totals[idx] += fee;
        }
        return totals;
    }

    /// <summary>Great-circle distance in metres.</summary>
    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double R = 6_371_000;
        double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * R * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>Rough minutes to cover a distance at the current speed (city traffic floor of 15 km/h); null when parked.</summary>
    public static int? EtaMinutes(double meters, decimal? speedKmph)
    {
        var kmph = Math.Max(15, (double)(speedKmph ?? 0));
        if (speedKmph is null or < 2) return null;
        return (int)Math.Ceiling(meters / 1000 / kmph * 60);
    }

    /// <summary>Index of the stop nearest to a point (for showing where the bus is along the route).</summary>
    public static int NearestStop(double lat, double lon, IReadOnlyList<(double Lat, double Lon)> stops)
    {
        var best = -1; var bestD = double.MaxValue;
        for (var i = 0; i < stops.Count; i++)
        {
            var d = DistanceMeters(lat, lon, stops[i].Lat, stops[i].Lon);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    /// <summary>Days until a document expires (negative when expired); null when no date is recorded.</summary>
    public static int? DaysLeft(DateOnly? validTill, DateOnly today) => validTill is { } v ? v.DayNumber - today.DayNumber : null;
}
