using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

/// <summary>
/// Sends queued deliveries for the current school. Each run claims due rows by moving their next-attempt time forward
/// (a lease) with a single conditional update, so several servers never send the same row twice. Failures are retried
/// with back-off (1 min, 5 min, 30 min, 2 h) and then marked Failed; "nothing to send to" is Skipped.
/// Push tickets are checked for receipts 15 minutes later; phones that uninstalled the app are forgotten.
/// </summary>
public sealed class NotificationDispatcher(IAppDbContext db, ChannelConfigService channels, NotificationSettingsService settings, IPushSender push, IClock clock)
{
    public sealed record RunResult(int Sent, int Failed, int Skipped, int Retrying);

    public async Task<RunResult> RunAsync(int batch, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var lease = now.AddMinutes(10).AddTicks(Random.Shared.Next(1, 9_999_999));
        var candidates = await db.NotificationLogs.Where(l => l.Status == DeliveryStatus.Queued && (l.NextAttemptAt == null || l.NextAttemptAt <= now))
            .OrderBy(l => l.CreatedAt).Select(l => l.Id).Take(batch).ToListAsync(ct);
        if (candidates.Count == 0) return new RunResult(0, 0, 0, 0);
        await db.NotificationLogs.Where(l => candidates.Contains(l.Id) && l.Status == DeliveryStatus.Queued && (l.NextAttemptAt == null || l.NextAttemptAt <= now))
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.NextAttemptAt, lease).SetProperty(l => l.Attempts, l => l.Attempts + 1), ct);
        var logs = await db.NotificationLogs.Include(l => l.Notification).Where(l => candidates.Contains(l.Id) && l.NextAttemptAt == lease).ToListAsync(ct);

        int sent = 0, failed = 0, skipped = 0, retrying = 0;
        void Fail(NotificationLog l, string error, bool permanent)
        {
            l.Error = error.Length > 500 ? error[..500] : error;
            if (!permanent && NotificationRouting.Backoff(l.Attempts) is { } wait) { l.NextAttemptAt = now + wait; retrying++; }
            else { l.Status = DeliveryStatus.Failed; l.NextAttemptAt = null; failed++; }
        }
        void Skip(NotificationLog l, string why) { l.Status = DeliveryStatus.Skipped; l.Error = why; l.NextAttemptAt = null; skipped++; }
        void Ok(NotificationLog l, string? id) { l.Status = DeliveryStatus.Sent; l.SentAt = now; l.ProviderMessageId = id; l.Error = null; l.NextAttemptAt = null; sent++; }

        // ---- push: one request for the whole batch ----
        var pushLogs = logs.Where(l => l.Channel == NotificationChannel.Push).ToList();
        if (pushLogs.Count > 0)
        {
            var userIds = pushLogs.Select(l => l.Notification.UserId).Distinct().ToList();
            var tokens = await db.DeviceTokens.Where(d => userIds.Contains(d.UserId)).Select(d => new { d.UserId, d.Token }).ToListAsync(ct);
            var expo = tokens.Where(t => NotificationRouting.IsExpoToken(t.Token)).ToList();
            var messages = new List<(NotificationLog Log, PushMessage Msg)>();
            foreach (var l in pushLogs)
            {
                var mine = expo.Where(t => t.UserId == l.Notification.UserId).Select(t => t.Token).Distinct().ToList();
                if (!push.Configured) { Skip(l, "Push notifications aren't set up on this server."); continue; }
                if (mine.Count == 0) { Skip(l, tokens.Any(t => t.UserId == l.Notification.UserId) ? "The app on this phone needs an update to get notifications." : "No phone with the app signed in."); continue; }
                var data = System.Text.Json.JsonSerializer.Serialize(new { type = l.Notification.Type, notificationId = l.NotificationId, data = l.Notification.DataJson });
                messages.AddRange(mine.Select(t => (l, new PushMessage(t, l.Notification.Title, l.Notification.Body, data))));
            }
            if (messages.Count > 0)
            {
                IReadOnlyList<PushTicket> tickets;
                try { tickets = await push.SendAsync(messages.Select(m => m.Msg).ToList(), ct); }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
                {
                    foreach (var l in messages.Select(m => m.Log).Distinct()) Fail(l, $"Push service unreachable: {e.Message}", false);
                    tickets = [];
                }
                var gone = new List<string>();
                foreach (var g in messages.GroupBy(m => m.Log))
                {
                    if (tickets.Count == 0) continue;
                    var mine = g.Select(m => tickets.FirstOrDefault(t => t.Token == m.Msg.Token)).Where(t => t is not null).Select(t => t!).ToList();
                    gone.AddRange(mine.Where(t => t.DeviceGone).Select(t => t.Token));
                    var okTickets = mine.Where(t => t.Ok && t.TicketId is not null).ToList();
                    if (okTickets.Count > 0)
                    {
                        Ok(g.Key, string.Join(';', okTickets.Select(t => $"{t.TicketId}|{t.Token}")));
                        g.Key.ReceiptCheckAt = now.AddMinutes(15);
                    }
                    else if (mine.Count > 0 && mine.All(t => t.DeviceGone)) Skip(g.Key, "The app was removed from the phone.");
                    else Fail(g.Key, mine.FirstOrDefault(t => !t.Ok)?.Error ?? "Push failed.", false);
                }
                if (gone.Count > 0) await db.DeviceTokens.Where(d => gone.Contains(d.Token)).ExecuteDeleteAsync(ct);
            }
        }

        // ---- SMS, email, WhatsApp: one message each ----
        var s = await settings.GetAsync(ct);
        var tz = TimeZoneInfo.FindSystemTimeZoneById(await db.Schools.Select(x => x.TimeZone).FirstOrDefaultAsync(ct) ?? "Asia/Kolkata");
        var localMidnight = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, tz)).ToDateTime(TimeOnly.MinValue);
        var startOfDay = TimeZoneInfo.ConvertTimeToUtc(localMidnight, tz);
        var smsToday = await db.NotificationLogs.CountAsync(l => l.Channel == NotificationChannel.Sms && l.SentAt >= startOfDay, ct);
        var recipientIds = logs.Select(l => l.Notification.UserId).Distinct().ToList();
        var langs = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => recipientIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.PreferredLanguage, ct);
        var schoolName = await db.Schools.Select(x => x.Name).FirstOrDefaultAsync(ct) ?? "School";
        foreach (var l in logs.Where(l => l.Channel != NotificationChannel.Push))
        {
            var config = await channels.EnabledAsync(l.Channel, ct);
            if (config is null) { Skip(l, $"{l.Channel} is switched off for this school."); continue; }
            if (l.Channel == NotificationChannel.Sms && smsToday >= s.SmsDailyLimit) { Skip(l, $"Daily SMS limit of {s.SmsDailyLimit} reached."); continue; }
            var lang = langs.GetValueOrDefault(l.Notification.UserId) ?? "en";
            var body = l.Channel == NotificationChannel.Sms ? NotificationRouting.SmsText(l.Notification.Title, l.Notification.Body, s.SmsSignature ?? schoolName) : l.Notification.Body;
            var result = await channels.SendAsync(config, new OutgoingMessage(l.Destination, l.Notification.Title, body, lang, "notice"), ct);
            if (result.Ok) { Ok(l, result.ProviderId); if (l.Channel == NotificationChannel.Sms) smsToday++; }
            else Fail(l, result.Error ?? "Not sent.", result.Permanent);
        }
        await db.SaveChangesAsync(ct);
        return new RunResult(sent, failed, skipped, retrying);
    }

    /// <summary>Asks the push service what happened to tickets sent at least 15 minutes ago.</summary>
    public async Task<int> CheckReceiptsAsync(int batch, CancellationToken ct)
    {
        if (!push.Configured) return 0;
        var now = clock.UtcNow;
        var logs = await db.NotificationLogs.Where(l => l.Channel == NotificationChannel.Push && l.Status == DeliveryStatus.Sent && l.ReceiptCheckAt != null && l.ReceiptCheckAt <= now)
            .OrderBy(l => l.ReceiptCheckAt).Take(batch).ToListAsync(ct);
        if (logs.Count == 0) return 0;
        var pairs = logs.SelectMany(l => (l.ProviderMessageId ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('|')).Where(p => p.Length == 2)
            .Select(p => (Log: l, Ticket: p[0], Token: p[1]))).ToList();
        IReadOnlyList<PushReceipt> receipts;
        try { receipts = await push.ReceiptsAsync(pairs.Select(p => p.Ticket).Distinct().ToList(), ct); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            foreach (var l in logs) l.ReceiptCheckAt = now.AddMinutes(15);
            await db.SaveChangesAsync(ct);
            return 0;
        }
        var gone = new List<string>();
        foreach (var l in logs)
        {
            var mine = pairs.Where(p => p.Log == l).Select(p => (p.Token, Receipt: receipts.FirstOrDefault(r => r.TicketId == p.Ticket))).ToList();
            gone.AddRange(mine.Where(m => m.Receipt?.DeviceGone == true).Select(m => m.Token));
            if (mine.Any(m => m.Receipt?.Ok == true)) { l.Status = DeliveryStatus.Delivered; l.DeliveredAt = now; }
            else if (mine.All(m => m.Receipt is not null)) { l.Status = DeliveryStatus.Failed; l.Error = mine.First().Receipt!.Error ?? "Not delivered."; }
            else if (now - (l.SentAt ?? now) > TimeSpan.FromHours(24)) { l.Status = DeliveryStatus.Delivered; l.DeliveredAt = now; l.Error = "No receipt after a day; assumed delivered."; }
            l.ReceiptCheckAt = l.Status == DeliveryStatus.Sent ? now.AddMinutes(30) : null;
        }
        if (gone.Count > 0) await db.DeviceTokens.Where(d => gone.Contains(d.Token)).ExecuteDeleteAsync(ct);
        await db.SaveChangesAsync(ct);
        return logs.Count;
    }
}
