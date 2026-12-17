namespace SchoolERP.Application.Library;

/// <summary>Pure library rules: due dates, late days and fines.</summary>
public static class LibraryMath
{
    /// <summary>Due date for a loan: issue date + loan days, moved past the school's closed days (Sundays, holidays).</summary>
    public static DateOnly DueDate(DateOnly issuedOn, int loanDays, Func<DateOnly, bool> isClosed)
    {
        var due = issuedOn.AddDays(Math.Max(1, loanDays));
        for (var i = 0; i < 31 && isClosed(due); i++) due = due.AddDays(1);
        return due;
    }

    /// <summary>Calendar days late after the grace period (0 if returned on time).</summary>
    public static int DaysLate(DateOnly dueOn, DateOnly returnedOn, int graceDays) =>
        Math.Max(0, returnedOn.DayNumber - dueOn.DayNumber - Math.Max(0, graceDays));

    /// <summary>Late fine: per day × days late, capped per book (a cap of 0 means no cap).</summary>
    public static decimal LateFine(int daysLate, decimal perDay, decimal maxPerBook)
    {
        if (daysLate <= 0 || perDay <= 0) return 0;
        var fine = daysLate * perDay;
        return maxPerBook > 0 ? Math.Min(fine, maxPerBook) : fine;
    }

    /// <summary>
    /// What a borrower owes when a loan closes: the late fine, plus the book's replacement cost if lost
    /// (a lost book's late fine still counts up to the day it was reported), plus any damage charge.
    /// </summary>
    public static decimal TotalCharge(decimal lateFine, bool lost, decimal? price, decimal damageCharge) =>
        Math.Round(lateFine + (lost ? price ?? 0 : 0) + Math.Max(0, damageCharge), 2);

    /// <summary>Next accession number after the highest one with the prefix (e.g. ACC00041 → ACC00042).</summary>
    public static string NextAccession(string prefix, IEnumerable<string> existing, int width = 5)
    {
        var max = 0;
        foreach (var a in existing)
            if (a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && int.TryParse(a[prefix.Length..], out var n) && n > max) max = n;
        return prefix + (max + 1).ToString().PadLeft(width, '0');
    }

    /// <summary>ISBN-10 or ISBN-13 with a valid check digit (hyphens and spaces ignored).</summary>
    public static bool IsValidIsbn(string isbn)
    {
        var s = new string(isbn.Where(c => char.IsDigit(c) || c is 'X' or 'x').ToArray()).ToUpperInvariant();
        if (s.Length == 10)
        {
            var sum = 0;
            for (var i = 0; i < 10; i++)
            {
                var v = s[i] == 'X' ? (i == 9 ? 10 : -1) : s[i] - '0';
                if (v < 0) return false;
                sum += v * (10 - i);
            }
            return sum % 11 == 0;
        }
        if (s.Length == 13 && s.All(char.IsDigit))
        {
            var sum = 0;
            for (var i = 0; i < 12; i++) sum += (s[i] - '0') * (i % 2 == 0 ? 1 : 3);
            return (10 - sum % 10) % 10 == s[12] - '0';
        }
        return false;
    }
}
