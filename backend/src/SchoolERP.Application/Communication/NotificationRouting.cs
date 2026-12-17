using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

/// <summary>Pure rules for delivering notices: category of a notice type, quiet hours, retry back-off and message text.</summary>
public static class NotificationRouting
{
    public static string Category(string type) => type switch
    {
        "STUDENT_ABSENT" or "LEAVE_APPROVED" or "LEAVE_REJECTED" or "LEAVE_REQUESTED" => "attendance",
        "FEE_REMINDER" or "FEE_DUE" or "PAYMENT_RECEIVED" or "REFUND_COMPLETED" => "fees",
        _ when type.StartsWith("HOMEWORK_") => "homework",
        "RESULT_PUBLISHED" or "MARKS_RETURNED" or "MARKS_SUBMITTED" => "exams",
        "ANNOUNCEMENT" or "ANNOUNCEMENT_REMINDER" => "announcements",
        "MESSAGE_NEW" => "messages",
        _ when type.StartsWith("MEETING_") => "meetings",
        _ when type.StartsWith("LIBRARY_") => "library",
        _ when type.StartsWith("ADMISSION_") => "admissions",
        _ when type.StartsWith("REPORT_") => "reports",
        _ when type.StartsWith("TRANSPORT_") || type == "BUS_APPROACHING" => "transport",
        _ when type.StartsWith("SUBSTITUTION_") => "staff",
        _ => "general",
    };

    /// <summary>
    /// The earliest moment a held-back channel may send. Quiet hours run from <paramref name="from"/> to <paramref name="to"/>
    /// in school-local time and may cross midnight (21:00–07:00). Returns <paramref name="nowUtc"/> outside quiet hours.
    /// </summary>
    public static DateTime NotBefore(DateTime nowUtc, TimeZoneInfo tz, string? from, string? to)
    {
        if (string.IsNullOrEmpty(from) || string.IsNullOrEmpty(to) || !TimeOnly.TryParse(from, out var qf) || !TimeOnly.TryParse(to, out var qt) || qf == qt) return nowUtc;
        var local = TimeZoneInfo.ConvertTimeFromUtc(nowUtc, tz);
        var t = TimeOnly.FromDateTime(local);
        var crossesMidnight = qf > qt;
        var quiet = crossesMidnight ? t >= qf || t < qt : t >= qf && t < qt;
        if (!quiet) return nowUtc;
        var day = DateOnly.FromDateTime(local);
        var endDay = crossesMidnight && t >= qf ? day.AddDays(1) : day;
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(endDay.ToDateTime(qt), DateTimeKind.Unspecified), tz);
    }

    /// <summary>Wait after a failed attempt: 1 min, 5 min, 30 min, 2 h; null once attempts are used up (the log is then Failed).</summary>
    public static TimeSpan? Backoff(int attemptsSoFar) => attemptsSoFar switch
    {
        1 => TimeSpan.FromMinutes(1), 2 => TimeSpan.FromMinutes(5), 3 => TimeSpan.FromMinutes(30), 4 => TimeSpan.FromHours(2), _ => null,
    };

    public const int MaxAttempts = 5;

    /// <summary>Plain text for SMS: "Title: body - signature", trimmed to <paramref name="max"/> characters.</summary>
    public static string SmsText(string title, string body, string? signature, int max = 300)
    {
        var sig = string.IsNullOrWhiteSpace(signature) ? "" : $" - {signature.Trim()}";
        var text = body.StartsWith(title, StringComparison.OrdinalIgnoreCase) ? body : $"{title}: {body}";
        text = string.Join(' ', text.Split((char[])['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        var room = max - sig.Length;
        if (text.Length > room) text = text[..Math.Max(0, room - 1)].TrimEnd() + "…";
        return text + sig;
    }

    /// <summary>Indian mobile numbers for SMS/WhatsApp providers: digits only with country code (91XXXXXXXXXX), or null.</summary>
    public static string? MobileForProvider(string? mobile)
    {
        if (string.IsNullOrWhiteSpace(mobile)) return null;
        var digits = new string(mobile.Where(char.IsDigit).ToArray());
        if (digits.Length == 10) digits = "91" + digits;
        if (digits.Length == 12 && digits.StartsWith("91") && digits[2] is >= '6' and <= '9') return digits;
        return null;
    }

    public static bool HeldByQuietHours(NotificationChannel c) => c is NotificationChannel.Push or NotificationChannel.Sms or NotificationChannel.WhatsApp;

    /// <summary>Expo push tokens (the app registers these); other tokens are from older app versions.</summary>
    public static bool IsExpoToken(string token) => token.StartsWith("ExponentPushToken[", StringComparison.Ordinal) || token.StartsWith("ExpoPushToken[", StringComparison.Ordinal);
}
