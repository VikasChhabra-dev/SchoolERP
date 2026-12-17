using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Fees;

/// <summary>
/// Pure fee arithmetic. Amounts are whole rupees except where a share or percentage needs paise; every split
/// adds back exactly to its total (the last part takes the rounding remainder). No database access here.
/// </summary>
public static class FeeMath
{
    /// <summary>How many times a head is charged in a year for an amount quoted "per occurrence".</summary>
    public static int Occurrences(FeeFrequency f) => f switch
    {
        FeeFrequency.Monthly => 12,
        FeeFrequency.Quarterly => 4,
        FeeFrequency.HalfYearly => 2,
        _ => 1
    };

    /// <summary>One-time and annual heads are charged whole in the first installment; recurring heads are spread by share.</summary>
    public static bool ChargedOnce(FeeFrequency f) => f is FeeFrequency.OneTime or FeeFrequency.Annual;

    public static decimal AnnualAmount(decimal perOccurrence, FeeFrequency f) => perOccurrence * Occurrences(f);

    /// <summary>Splits <paramref name="total"/> by percentage shares (summing to 100) into whole-rupee parts that add up exactly.</summary>
    public static IReadOnlyList<decimal> Split(decimal total, IReadOnlyList<decimal> shares)
    {
        if (shares.Count == 0) return [];
        var parts = new decimal[shares.Count];
        decimal used = 0;
        for (var i = 0; i < shares.Count - 1; i++)
        {
            parts[i] = Math.Round(total * shares[i] / 100m, 0, MidpointRounding.AwayFromZero);
            used += parts[i];
        }
        parts[^1] = total - used;
        return parts;
    }

    /// <summary>Equal shares for <paramref name="count"/> installments (to 4 decimals; the last one takes the remainder).</summary>
    public static IReadOnlyList<decimal> EqualShares(int count)
    {
        if (count <= 0) return [];
        var each = Math.Round(100m / count, 4, MidpointRounding.ToZero);
        var list = Enumerable.Repeat(each, count).ToArray();
        list[^1] = 100m - each * (count - 1);
        return list;
    }

    /// <summary>Amount of one head for each installment (in installment order).</summary>
    public static IReadOnlyList<decimal> HeadPerInstallment(decimal perOccurrence, FeeFrequency f, IReadOnlyList<decimal> shares)
    {
        var annual = AnnualAmount(perOccurrence, f);
        if (ChargedOnce(f)) return shares.Select((_, i) => i == 0 ? annual : 0m).ToList();
        return Split(annual, shares);
    }

    public sealed record ConcessionTerm(Guid? HeadId, DiscountType Type, decimal Value);
    public sealed record DemandLine(Guid Id, Guid HeadId, decimal Gross);

    /// <summary>
    /// Discount per demand. A percentage applies to every matching demand; a fixed concession is an amount for the
    /// session, spread over the matching demands in proportion to their gross. A demand is never discounted below zero.
    /// A concession with no head applies to all heads.
    /// </summary>
    public static Dictionary<Guid, decimal> Discounts(IReadOnlyList<DemandLine> demands, IReadOnlyList<ConcessionTerm> concessions)
    {
        var result = demands.ToDictionary(d => d.Id, _ => 0m);
        foreach (var c in concessions)
        {
            var match = demands.Where(d => (c.HeadId is null || d.HeadId == c.HeadId) && d.Gross > 0).ToList();
            if (match.Count == 0) continue;
            if (c.Type == DiscountType.Percentage)
            {
                foreach (var d in match) result[d.Id] += Math.Round(d.Gross * c.Value / 100m, 0, MidpointRounding.AwayFromZero);
            }
            else
            {
                var gross = match.Sum(d => d.Gross);
                var amount = Math.Min(c.Value, gross);
                var parts = Split(amount, match.Select(d => d.Gross * 100m / gross).ToList());
                for (var i = 0; i < match.Count; i++) result[match[i].Id] += parts[i];
            }
        }
        foreach (var d in demands) result[d.Id] = Math.Clamp(result[d.Id], 0, d.Gross);
        return result;
    }

    /// <summary>
    /// Late fee due on a demand today. Nothing until the due date plus grace has passed, and nothing if the
    /// principal (net of discount, before late fee) is fully paid. Fixed: once. Percentage: of the net amount.
    /// Per day: for each day after the grace period. Capped at the rule's maximum.
    /// </summary>
    public static decimal LateFee(LateFeeType type, decimal value, decimal? maximum, int graceDays, DateOnly dueDate,
        decimal netBeforeLate, decimal principalOutstanding, DateOnly today)
    {
        var start = dueDate.AddDays(graceDays);
        if (today <= start || principalOutstanding <= 0) return 0;
        var fee = type switch
        {
            LateFeeType.Fixed => value,
            LateFeeType.Percentage => Math.Round(netBeforeLate * value / 100m, 0, MidpointRounding.AwayFromZero),
            LateFeeType.PerDay => value * (today.DayNumber - start.DayNumber),
            _ => 0
        };
        if (maximum is { } max) fee = Math.Min(fee, max);
        return Math.Max(0, fee);
    }

    public sealed record OpenDemand(Guid Id, decimal Outstanding, DateOnly DueDate, int Order);

    /// <summary>Allocates a payment to demands, oldest due first (then by order). Throws if the amount exceeds what is due.</summary>
    public static IReadOnlyList<(Guid DemandId, decimal Amount)> Allocate(decimal amount, IReadOnlyList<OpenDemand> demands)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be positive.");
        var due = demands.Where(d => d.Outstanding > 0).Sum(d => d.Outstanding);
        if (amount > due) throw new InvalidOperationException($"The amount is more than the {due:0.##} due.");
        var left = amount;
        var result = new List<(Guid, decimal)>();
        foreach (var d in demands.Where(d => d.Outstanding > 0).OrderBy(d => d.DueDate).ThenBy(d => d.Order))
        {
            if (left <= 0) break;
            var take = Math.Min(left, d.Outstanding);
            result.Add((d.Id, take));
            left -= take;
        }
        return result;
    }

    public static DemandStatus StatusOf(decimal net, decimal paid, decimal discount, DemandStatus current)
    {
        if (current is DemandStatus.Cancelled or DemandStatus.CarriedForward or DemandStatus.Waived) return current;
        if (paid >= net) return discount > 0 && net == 0 ? DemandStatus.Waived : DemandStatus.Paid;
        return paid > 0 ? DemandStatus.PartiallyPaid : DemandStatus.Unpaid;
    }

    /// <summary>Indian grouping for amounts in words on receipts: "Twelve Thousand Five Hundred Rupees Only".</summary>
    public static string InWords(decimal amount)
    {
        var rupees = (long)Math.Floor(Math.Abs(amount));
        var paise = (int)Math.Round((Math.Abs(amount) - rupees) * 100);
        var words = rupees == 0 ? "Zero" : Words(rupees);
        var s = $"{words} Rupees";
        if (paise > 0) s += $" and {Words(paise)} Paise";
        return s + " Only";
    }

    private static readonly string[] Ones = ["", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten", "Eleven", "Twelve",
        "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"];
    private static readonly string[] Tens = ["", "", "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"];

    private static string Words(long n)
    {
        var parts = new List<string>();
        void Add(long v, string unit) { if (v > 0) parts.Add($"{Below1000(v)} {unit}".Trim()); }
        Add(n / 10000000, "Crore"); n %= 10000000;
        Add(n / 100000, "Lakh"); n %= 100000;
        Add(n / 1000, "Thousand"); n %= 1000;
        if (n > 0) parts.Add(Below1000(n));
        return string.Join(" ", parts);
    }

    private static string Below1000(long n)
    {
        var s = new List<string>();
        if (n >= 100) { s.Add($"{Ones[n / 100]} Hundred"); n %= 100; }
        if (n >= 20) { s.Add(Tens[n / 10] + (n % 10 > 0 ? $"-{Ones[n % 10]}" : "")); }
        else if (n > 0) s.Add(Ones[n]);
        return string.Join(" ", s);
    }
}
