using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Transport;

/// <summary>
/// FeeMode: "stop" — the transport head's dues come from the student's stop fee for each month they use transport;
/// "structure" — the class fee structure's transport amount applies to everyone who uses transport.
/// LinkFees: assigning a student switches the transport head on (and removing switches it off).
/// </summary>
public sealed record TransportSettings(string FeeMode, bool LinkFees, IReadOnlyList<int> SkipMonths, bool NotifyApproach, int ApproachRadiusMeters,
    int ExpiryWarningDays, int GpsRetentionDays)
{
    public static TransportSettings Default => new("stop", true, [], true, 800, 30, 7);
}

public sealed class TransportSettingsValidator : AbstractValidator<TransportSettings>
{
    public TransportSettingsValidator()
    {
        RuleFor(x => x.FeeMode).Must(m => m is "stop" or "structure").WithMessage("Choose stop fees or the class fee structure.");
        RuleFor(x => x.SkipMonths).Must(m => m.All(x => x is >= 1 and <= 12) && m.Count < 12).WithMessage("Months are 1–12, and at least one month must be charged.");
        RuleFor(x => x.ApproachRadiusMeters).InclusiveBetween(100, 5000);
        RuleFor(x => x.ExpiryWarningDays).InclusiveBetween(1, 120);
        RuleFor(x => x.GpsRetentionDays).InclusiveBetween(1, 90);
    }
}

public sealed class TransportSettingsService(IAppDbContext db)
{
    public const string Key = "transport";
    private TransportSettings? _cached;

    public async Task<TransportSettings> GetAsync(CancellationToken ct) => _cached ??= await LoadAsync(db, ct);

    public static async Task<TransportSettings> LoadAsync(IAppDbContext db, CancellationToken ct)
    {
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        return row is null ? TransportSettings.Default : JsonSerializer.Deserialize<TransportSettings>(row.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? TransportSettings.Default;
    }

    public async Task<TransportSettings> SaveAsync(TransportSettings s, CancellationToken ct)
    {
        var clean = s with { SkipMonths = s.SkipMonths.Distinct().Order().ToList() };
        var json = JsonSerializer.Serialize(clean, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json }); else row.Value = json;
        await db.SaveChangesAsync(ct);
        return _cached = clean;
    }
}

/// <summary>Stop-based transport dues for the fee engine.</summary>
public static class TransportFees
{
    /// <summary>
    /// When the school charges by stop and the student has transport assignments in the session, the transport head's amount
    /// per installment; otherwise null (the fee structure's amount applies, e.g. transport arranged outside the module).
    /// </summary>
    public static async Task<(Guid HeadId, decimal[] PerInstallment)?> PlanAsync(IAppDbContext db, Guid studentId, Guid sessionId, IReadOnlyList<DateOnly> dueDates, CancellationToken ct)
    {
        var settings = await TransportSettingsService.LoadAsync(db, ct);
        if (settings.FeeMode != "stop") return null;
        var uses = await db.StudentTransportMappings.AsNoTracking().Where(m => m.StudentId == studentId && m.AcademicSessionId == sessionId)
            .Select(m => new TransportMath.Use(m.FromDate, m.ToDate, m.TransportStop.MonthlyFee)).ToListAsync(ct);
        if (uses.Count == 0) return null;
        var head = await db.FeeCategories.AsNoTracking().Where(c => c.Code == ModuleFeeLink.TransportCode).Select(c => (Guid?)c.Id).FirstOrDefaultAsync(ct);
        if (head is null) return null;
        var session = await db.AcademicSessions.AsNoTracking().FirstAsync(s => s.Id == sessionId, ct);
        var months = TransportMath.ChargedMonths(session.StartDate, session.EndDate, uses, settings.SkipMonths);
        return (head.Value, TransportMath.ByInstallment(months, dueDates));
    }
}
