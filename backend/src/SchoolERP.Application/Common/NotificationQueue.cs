using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Communication;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Common;

/// <summary>A notice in English and Hindi; the recipient's preferred language picks one.</summary>
public sealed record Notice(string Type, string TitleEn, string BodyEn, string TitleHi, string BodyHi, object Data);

/// <summary>
/// Records in-app notifications and queues delivery on the channels the school's rules give the notice's category
/// (push to the user's phones, SMS/WhatsApp to their mobile, email to their address). Quiet hours hold back push, SMS and
/// WhatsApp until the morning unless the notice is urgent. Adds to the change tracker only; the caller saves. The same
/// notice (type + data) is never queued twice for one user.
/// </summary>
public sealed class NotificationQueue(IAppDbContext db, NotificationSettingsService settings, ChannelConfigService channels, IClock clock)
{
    private TimeZoneInfo? _tz;

    public Task AddAsync(IEnumerable<Guid> userIds, Notice notice, CancellationToken ct) => AddAsync(userIds, notice, NoticeOptions.Default, ct);

    public async Task<int> AddAsync(IEnumerable<Guid> userIds, Notice notice, NoticeOptions options, CancellationToken ct)
    {
        var users = userIds.Distinct().ToList();
        if (users.Count == 0) return 0;
        var data = System.Text.Json.JsonSerializer.Serialize(notice.Data);
        var already = await db.Notifications.AsNoTracking().Where(n => n.Type == notice.Type && n.DataJson == data && users.Contains(n.UserId))
            .Select(n => n.UserId).ToListAsync(ct);
        var people = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => users.Contains(u.Id) && u.IsActive)
            .Select(u => new { u.Id, u.PreferredLanguage, u.Mobile, u.Email }).ToDictionaryAsync(u => u.Id, ct);

        var s = await settings.GetAsync(ct);
        var rule = s.RuleFor(NotificationRouting.Category(notice.Type));
        var extra = options.ExtraChannels ?? [];
        var sms = (rule.Sms || extra.Contains(NotificationChannel.Sms)) && await channels.EnabledAsync(NotificationChannel.Sms, ct) is not null;
        var email = (rule.Email || extra.Contains(NotificationChannel.Email)) && await channels.EnabledAsync(NotificationChannel.Email, ct) is not null;
        var whatsapp = (rule.WhatsApp || extra.Contains(NotificationChannel.WhatsApp)) && await channels.EnabledAsync(NotificationChannel.WhatsApp, ct) is not null;
        var now = clock.UtcNow;
        _tz ??= TimeZoneInfo.FindSystemTimeZoneById(await db.Schools.Select(x => x.TimeZone).FirstOrDefaultAsync(ct) ?? "Asia/Kolkata");
        DateTime? held = options.Urgent ? null : NotificationRouting.NotBefore(now, _tz, s.QuietFrom, s.QuietTo) is var nb && nb > now ? nb : null;

        var count = 0;
        foreach (var uid in users.Where(u => people.ContainsKey(u) && !already.Contains(u)))
        {
            var p = people[uid];
            var hi = p.PreferredLanguage == "hi";
            var n = new Notification { UserId = uid, Type = notice.Type, DataJson = data, Title = hi ? notice.TitleHi : notice.TitleEn, Body = hi ? notice.BodyHi : notice.BodyEn };
            db.Notifications.Add(n);
            count++;
            void Log(NotificationChannel c, string dest) => db.NotificationLogs.Add(new NotificationLog
            {
                NotificationId = n.Id, Channel = c, Destination = dest, Status = DeliveryStatus.Queued, NextAttemptAt = NotificationRouting.HeldByQuietHours(c) ? held : null
            });
            if (rule.Push || options.ForcePush) Log(NotificationChannel.Push, "user-devices");
            var mobile = NotificationRouting.MobileForProvider(p.Mobile);
            if (sms && mobile is not null) Log(NotificationChannel.Sms, mobile);
            if (whatsapp && mobile is not null) Log(NotificationChannel.WhatsApp, mobile);
            if (email && !string.IsNullOrWhiteSpace(p.Email)) Log(NotificationChannel.Email, p.Email!);
        }
        return count;
    }

    /// <summary>Logins to tell about a student: the student and every parent with a login.</summary>
    public async Task<List<Guid>> StudentAndParentUsersAsync(IReadOnlyCollection<Guid> studentIds, CancellationToken ct)
    {
        var own = await db.Students.Where(s => studentIds.Contains(s.Id) && s.UserId != null).Select(s => s.UserId!.Value).ToListAsync(ct);
        var parents = await db.ParentStudentMappings.Where(m => studentIds.Contains(m.StudentId) && m.Parent.UserId != null)
            .Select(m => m.Parent.UserId!.Value).ToListAsync(ct);
        return own.Concat(parents).Distinct().ToList();
    }
}

/// <summary>Extra channels on top of the category's rule (announcements), urgency (ignores quiet hours).</summary>
public sealed record NoticeOptions(IReadOnlyList<NotificationChannel>? ExtraChannels, bool Urgent, bool ForcePush)
{
    public static readonly NoticeOptions Default = new(null, false, false);
}
