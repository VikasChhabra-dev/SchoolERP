using System.Text.Json;
using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.People;

/// <summary>
/// Formats per school. Tokens: {YYYY} / {YY} = start year of the session, {SEQ:n} = counter padded to n digits.
/// A counter restarts every year when its format contains {YYYY} or {YY}.
/// </summary>
public sealed record NumberingSettings(string AdmissionFormat, string EmployeeFormat, string TransferCertificateFormat)
{
    public static NumberingSettings Default => new("{YYYY}/{SEQ:4}", "EMP{SEQ:4}", "TC/{YYYY}/{SEQ:3}");
}

public sealed class NumberingSettingsValidator : AbstractValidator<NumberingSettings>
{
    public NumberingSettingsValidator()
    {
        foreach (var rule in new[] { RuleFor(x => x.AdmissionFormat), RuleFor(x => x.EmployeeFormat), RuleFor(x => x.TransferCertificateFormat) })
            rule.NotEmpty().MaximumLength(40).Must(f => Regex.IsMatch(f, @"\{SEQ:[1-9]\}"))
                .WithMessage("Include a counter like {SEQ:4}.")
                .Must(f => Regex.IsMatch(Regex.Replace(f, @"\{(YYYY|YY|SEQ:[1-9])\}", ""), "^[A-Za-z0-9/_-]*$"))
                .WithMessage("Only letters, digits, / - _ and the tokens {YYYY}, {YY}, {SEQ:n} are allowed.");
    }
}

public enum NumberKind { Admission, Employee, TransferCertificate }

public sealed class NumberingService(IAppDbContext db)
{
    public const string SettingsKey = "numbering";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<NumberingSettings> GetSettingsAsync(CancellationToken ct)
    {
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingsKey, ct);
        return row is null ? NumberingSettings.Default : JsonSerializer.Deserialize<NumberingSettings>(row.Value, Json) ?? NumberingSettings.Default;
    }

    public async Task<NumberingSettings> SaveSettingsAsync(NumberingSettings s, CancellationToken ct)
    {
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == SettingsKey, ct);
        var json = JsonSerializer.Serialize(s, Json);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = SettingsKey, Value = json });
        else row.Value = json;
        await db.SaveChangesAsync(ct);
        return s;
    }

    /// <summary>Reserves the next <paramref name="count"/> numbers. Commits immediately, so a failed save afterwards can leave a gap.</summary>
    public async Task<IReadOnlyList<string>> NextAsync(NumberKind kind, int year, int count, CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        var format = kind switch
        {
            NumberKind.Admission => settings.AdmissionFormat,
            NumberKind.Employee => settings.EmployeeFormat,
            _ => settings.TransferCertificateFormat
        };
        var yearly = format.Contains("{YY");
        var key = $"{kind}".ToLowerInvariant() + (yearly ? $":{year}" : "");

        for (var attempt = 0; ; attempt++)
        {
            var seq = await db.NumberSequences.FirstOrDefaultAsync(s => s.Key == key, ct);
            long first;
            if (seq is null)
            {
                seq = new NumberSequence { Key = key, NextValue = 1 + count };
                db.NumberSequences.Add(seq);
                first = 1;
            }
            else
            {
                first = seq.NextValue;
                seq.NextValue += count;
            }
            try
            {
                await db.SaveChangesAsync(ct);
                return Enumerable.Range(0, count).Select(i => Format(format, year, first + i)).ToList();
            }
            catch (DbUpdateException) when (attempt < 5)
            {
                // Another request took the same numbers (concurrency token or first-insert race): reload and retry.
                ((DbContext)db).Entry(seq).State = EntityState.Detached;
            }
        }
    }

    public static string Format(string format, int year, long seq) =>
        Regex.Replace(format.Replace("{YYYY}", year.ToString()).Replace("{YY}", (year % 100).ToString("D2")),
            @"\{SEQ:([1-9])\}", m => seq.ToString().PadLeft(int.Parse(m.Groups[1].Value), '0'));
}
