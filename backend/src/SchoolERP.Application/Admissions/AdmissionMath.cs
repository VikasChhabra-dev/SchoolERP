using System.Security.Cryptography;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Admissions;

/// <summary>Pure rules for admissions (unit-tested).</summary>
public static class AdmissionMath
{
    /// <summary>10-digit Indian mobile (6–9 first digit), accepting +91 / 0 prefixes and spaces. Null if not valid.</summary>
    public static string? Mobile(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var d = new string(input.Where(char.IsDigit).ToArray());
        if (d.Length == 12 && d.StartsWith("91")) d = d[2..];
        else if (d.Length == 11 && d.StartsWith('0')) d = d[1..];
        return d.Length == 10 && d[0] is >= '6' and <= '9' ? d : null;
    }

    /// <summary>Age in years with one decimal (e.g. 5.7), on the given date.</summary>
    public static decimal AgeYears(DateOnly dob, DateOnly on)
    {
        if (on <= dob) return 0;
        var years = on.Year - dob.Year;
        var lastBirthday = dob.AddYears(years);
        if (lastBirthday > on) { years--; lastBirthday = dob.AddYears(years); }
        var next = dob.AddYears(years + 1);
        var fraction = (decimal)(on.DayNumber - lastBirthday.DayNumber) / (next.DayNumber - lastBirthday.DayNumber);
        return Math.Round(years + fraction, 1, MidpointRounding.ToZero);
    }

    /// <summary>Null when the age fits the class rule; otherwise a sentence for the family.</summary>
    public static string? AgeProblem(DateOnly dob, DateOnly on, decimal? min, decimal? max, string className)
    {
        var age = AgeYears(dob, on);
        if (min is { } lo && age < lo) return $"For {className} the child should be at least {Years(lo)} on {on:dd MMM yyyy} (is {Years(age)}).";
        if (max is { } hi && age >= hi + 1) return $"For {className} the child should be under {Years(hi + 1)} on {on:dd MMM yyyy} (is {Years(age)}).";
        return null;
    }

    private static string Years(decimal y) => y == Math.Floor(y) ? $"{y:0} years" : $"{y:0.#} years";

    /// <summary>APP/2027/0042 style: prefix, session start year, 4-digit sequence.</summary>
    public static string ApplicationNumber(string prefix, int year, int seq) => $"{prefix.ToUpperInvariant()}/{year}/{seq:D4}";

    public static int? SequenceOf(string number)
    {
        var last = number.Split('/').LastOrDefault();
        return int.TryParse(last, out var n) ? n : null;
    }

    private const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";   // no 0/O, 1/I/L

    /// <summary>Readable 10-character code shown as XXXXX-XXXXX (about 50 bits).</summary>
    public static string NewTrackingCode()
    {
        Span<char> c = stackalloc char[10];
        for (var i = 0; i < c.Length; i++) c[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
        return $"{new string(c[..5])}-{new string(c[5..])}";
    }

    /// <summary>Case, spaces and dashes don't matter when the family types the code.</summary>
    public static string NormaliseCode(string code) => new string(code.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    public const int MaxTrackingFailures = 10;

    public static bool IsOpen(AdmissionStatus s) => s is AdmissionStatus.Submitted or AdmissionStatus.UnderReview or AdmissionStatus.Waitlisted or AdmissionStatus.Approved;

    /// <summary>Which office actions are allowed from a status (the website shows exactly these buttons).</summary>
    public static IReadOnlyList<string> Actions(AdmissionStatus s) => s switch
    {
        AdmissionStatus.Submitted => ["review", "approve", "waitlist", "reject", "withdraw"],
        AdmissionStatus.UnderReview => ["approve", "waitlist", "reject", "withdraw"],
        AdmissionStatus.Waitlisted => ["approve", "reject", "withdraw"],
        AdmissionStatus.Approved => ["enrol", "waitlist", "reject", "withdraw"],
        AdmissionStatus.Rejected or AdmissionStatus.Withdrawn => ["reopen"],
        _ => []
    };

    public static AdmissionStatus Target(string action) => action switch
    {
        "review" or "reopen" => AdmissionStatus.UnderReview,
        "approve" => AdmissionStatus.Approved,
        "reject" => AdmissionStatus.Rejected,
        "waitlist" => AdmissionStatus.Waitlisted,
        "withdraw" => AdmissionStatus.Withdrawn,
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    /// <summary>Seats left for offers; null when the class has no seat limit.</summary>
    public static int? SeatsLeft(int? seats, int offered, int enrolled) => seats is null ? null : Math.Max(0, seats.Value - offered - enrolled);

    /// <summary>The portal is open when switched on, within its dates, and the class is open.</summary>
    public static string? ClosedReason(bool portalOpen, DateOnly? opensOn, DateOnly? closesOn, DateOnly today)
    {
        if (!portalOpen) return "Online admissions are not open at the moment.";
        if (opensOn is { } o && today < o) return $"Online admissions open on {o:dd MMM yyyy}.";
        if (closesOn is { } c && today > c) return $"Online admissions closed on {c:dd MMM yyyy}.";
        return null;
    }

    public static string StatusText(AdmissionStatus s, string lang) => (s, lang) switch
    {
        (AdmissionStatus.Submitted, "hi") => "प्राप्त हुआ",
        (AdmissionStatus.UnderReview, "hi") => "जाँच में",
        (AdmissionStatus.Approved, "hi") => "स्वीकृत",
        (AdmissionStatus.Rejected, "hi") => "अस्वीकृत",
        (AdmissionStatus.Waitlisted, "hi") => "प्रतीक्षा सूची में",
        (AdmissionStatus.Enrolled, "hi") => "प्रवेश पूर्ण",
        (AdmissionStatus.Withdrawn, "hi") => "वापस लिया गया",
        (AdmissionStatus.UnderReview, _) => "Under review",
        (AdmissionStatus.Waitlisted, _) => "Waitlisted",
        _ => s.ToString()
    };
}
