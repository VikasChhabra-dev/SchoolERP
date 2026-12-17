namespace SchoolERP.Application.Common;

/// <summary>Thrown when code tries to write across tenants or mutate a financial record.</summary>
public sealed class DomainRuleViolationException(string message) : Exception(message);

public abstract class AppException(string message) : Exception(message);
public sealed class NotFoundException : AppException
{
    public NotFoundException(string what) : base($"{what} was not found.") { }
    private NotFoundException(string message, bool _) : base(message) { }
    /// <summary>A 404 with the whole message given (e.g. "No application matches that number and code.").</summary>
    public static NotFoundException Message(string message) => new(message, true);
}
public sealed class ForbiddenException(string message = "You do not have permission to do this.") : AppException(message);
public sealed class ConflictException(string message) : AppException(message);
public sealed class UnauthorizedAppException(string message = "Invalid credentials.") : AppException(message);
public sealed class TooManyRequestsException(string message) : AppException(message);
public sealed class BusinessRuleException(string message) : AppException(message);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}

public record PageQuery
{
    private int _page = 1;
    private int _pageSize = 20;
    public int Page { get => _page; init => _page = Math.Max(1, value); }
    public int PageSize { get => _pageSize; init => _pageSize = Math.Clamp(value, 1, 200); }
    public string? Search { get; init; }
    public string? Sort { get; init; }          // e.g. "name" or "-createdAt"
    public int Skip => (Page - 1) * PageSize;
}

public static class Identifiers
{
    /// <summary>Normalises Indian mobile numbers to E.164 (+91XXXXXXXXXX). Returns null if not a mobile.</summary>
    public static string? NormalizeMobile(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var digits = new string(input.Where(char.IsDigit).ToArray());
        if (input.TrimStart().StartsWith('+')) return digits.Length is >= 10 and <= 15 ? "+" + digits : null;
        if (digits.Length == 10 && digits[0] is >= '6' and <= '9') return "+91" + digits;
        if (digits.Length == 12 && digits.StartsWith("91")) return "+" + digits;
        if (digits.Length == 11 && digits.StartsWith('0')) return "+91" + digits[1..];
        return null;
    }

    public static string? NormalizeEmail(string? input) =>
        string.IsNullOrWhiteSpace(input) || !input.Contains('@') ? null : input.Trim().ToUpperInvariant();

    public static bool LooksLikeEmail(string input) => input.Contains('@');
}
