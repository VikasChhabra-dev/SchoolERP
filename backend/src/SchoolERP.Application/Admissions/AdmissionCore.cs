using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Communication;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Admissions;

public sealed class AdmissionOptions
{
    /// <summary>Where the public admission pages live (the website), used in links sent to families.</summary>
    public string PortalBaseUrl { get; set; } = "http://localhost:3000";
}

public sealed class AdmissionSettingsService(IAppDbContext db)
{
    public const string Key = "admissions";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private AdmissionSettings? _cached;

    public async Task<AdmissionSettings> GetAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        return _cached = row is null ? AdmissionSettings.Default : JsonSerializer.Deserialize<AdmissionSettings>(row.Value, Json) ?? AdmissionSettings.Default;
    }

    public async Task<AdmissionSettings> SaveAsync(AdmissionSettings s, CancellationToken ct)
    {
        if (s.SessionId is { } sid && !await db.AcademicSessions.AnyAsync(x => x.Id == sid, ct)) throw new BusinessRuleException("Choose a session of this school.");
        var classIds = s.Classes.Select(c => c.ClassId).ToList();
        if (await db.Classes.CountAsync(c => classIds.Contains(c.Id), ct) != classIds.Count) throw new BusinessRuleException("A class in the list doesn't belong to this school.");
        var clean = s with
        {
            NumberPrefix = s.NumberPrefix.Trim().ToUpperInvariant(),
            Instructions = string.IsNullOrWhiteSpace(s.Instructions) ? null : s.Instructions.Trim(),
            InstructionsHi = string.IsNullOrWhiteSpace(s.InstructionsHi) ? null : s.InstructionsHi.Trim(),
            Documents = s.Documents.Select(d => d with { Label = d.Label.Trim() }).ToList()
        };
        var json = JsonSerializer.Serialize(clean, Json);
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json }); else row.Value = json;
        await db.SaveChangesAsync(ct);
        return _cached = clean;
    }

    /// <summary>The session admissions are for: the configured one, else the next session, else the current one.</summary>
    public async Task<AcademicSession> TargetSessionAsync(CancellationToken ct)
    {
        var s = await GetAsync(ct);
        if (s.SessionId is { } id && await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } chosen) return chosen;
        var current = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.IsCurrent, ct)
                      ?? throw new BusinessRuleException("Set up an academic session first.");
        return await db.AcademicSessions.AsNoTracking().Where(x => x.StartDate > current.StartDate && !x.IsLocked).OrderBy(x => x.StartDate).FirstOrDefaultAsync(ct) ?? current;
    }

    public static string Label(AdmissionSettings s, string code) =>
        s.Documents.FirstOrDefault(d => d.Code == code)?.Label ?? AdmissionSettings.DefaultDocuments.FirstOrDefault(d => d.Code == code)?.Label ?? code.Replace('_', ' ');
}

public sealed class AdmissionAccess(ICurrentUser caller)
{
    public Guid? UserId => caller.UserId;
    public bool CanManage => caller.HasPermission(PermissionCatalog.Codes.AdmissionsManage);
    public void EnsureManage() { if (!CanManage) throw new ForbiddenException(); }
    public void EnsureEnrol()
    {
        EnsureManage();
        if (!caller.HasPermission(PermissionCatalog.Codes.StudentsManage)) throw new ForbiddenException("Enrolling needs the permission to admit students as well.");
    }
}

/// <summary>Timeline entries and messages to the family (SMS and email through the school's providers; the result is logged on the timeline).</summary>
public sealed class AdmissionTimeline(IAppDbContext db, IClock clock, ChannelConfigService channels, NotificationSettingsService notices, AdmissionSettingsService settings)
{
    public void Add(Guid applicationId, string kind, string text, bool visible, Guid? userId) =>
        db.AdmissionActivities.Add(new AdmissionActivity { AdmissionApplicationId = applicationId, Kind = kind, Text = text.Length > 2000 ? text[..2000] : text, Visible = visible, UserId = userId, At = clock.UtcNow });

    /// <summary>Sends now and records what happened. Never throws: a failed SMS must not undo the decision it reports.</summary>
    public async Task<bool> MessageAsync(AdmissionApplication app, string title, string textEn, string textHi, CancellationToken ct, bool force = false, string? secret = null)
    {
        if (!force && !(await settings.GetAsync(ct)).NotifyApplicants) return false;
        var form = JsonSerializer.Deserialize<ApplicationForm>(app.StudentDataJson, AdmissionSettingsService.Json);
        var lang = form?.Language == "hi" ? "hi" : "en";
        var body = lang == "hi" ? textHi : textEn;
        var signature = (await notices.GetAsync(ct)).SmsSignature ?? await db.Schools.Select(s => s.Name).FirstAsync(ct);
        var sent = new List<string>();
        var failed = new List<string>();
        try
        {
            if (NotificationRouting.MobileForProvider(app.ApplicantMobile) is { } to && await channels.EnabledAsync(NotificationChannel.Sms, ct) is { } sms)
            {
                var r = await channels.SendAsync(sms, new OutgoingMessage(to, title, NotificationRouting.SmsText(title, body, signature), lang, "notice"), ct);
                (r.Ok ? sent : failed).Add("SMS");
            }
            if (!string.IsNullOrWhiteSpace(app.ApplicantEmail) && await channels.EnabledAsync(NotificationChannel.Email, ct) is { } email)
            {
                var r = await channels.SendAsync(email, new OutgoingMessage(app.ApplicantEmail, title, body, lang, "notice"), ct);
                (r.Ok ? sent : failed).Add("email");
            }
        }
        catch (Exception e) when (e is not OperationCanceledException) { failed.Add("provider error"); }
        if (secret is not null) body = body.Replace(secret, "•••••-•••••");   // the office never sees the family's tracking code
        var note = sent.Count > 0 ? $"Sent by {string.Join(" and ", sent)}: {body}" : failed.Count > 0 ? $"Not sent ({string.Join(", ", failed)} failed): {body}"
            : $"Not sent (no SMS or email provider is switched on): {body}";
        Add(app.Id, "message", note, false, null);
        return sent.Count > 0;
    }
}

/// <summary>Application numbers per session, taken under a row lock on the settings row so two submissions never share one.</summary>
public sealed class AdmissionNumbering(IAppDbContext db)
{
    public async Task<string> NextAsync(string prefix, AcademicSession session, CancellationToken ct)
    {
        var year = session.StartDate.Year;
        var start = $"{prefix.ToUpperInvariant()}/{year}/";
        var numbers = await db.AdmissionApplications.IgnoreQueryFilters().Where(a => a.SchoolId == session.SchoolId && a.ApplicationNumber.StartsWith(start))
            .Select(a => a.ApplicationNumber).ToListAsync(ct);
        var max = numbers.Select(AdmissionMath.SequenceOf).Where(n => n is not null).Select(n => n!.Value).DefaultIfEmpty(0).Max();
        return AdmissionMath.ApplicationNumber(prefix, year, max + 1);
    }
}
