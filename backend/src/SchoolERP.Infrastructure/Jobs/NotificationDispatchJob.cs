using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Common;
using SchoolERP.Application.Communication;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Infrastructure.Jobs;

/// <summary>
/// Every 15 seconds: publishes scheduled notices that are due, then sends queued deliveries (push, SMS, email, WhatsApp)
/// school by school, and every few minutes checks push receipts. Safe to run on several servers (rows are leased).
/// </summary>
public sealed class NotificationDispatchJob(IServiceProvider services, IConfiguration config, ILogger<NotificationDispatchJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!config.GetValue("Jobs:Enabled", true)) return;
        try { await Task.Delay(TimeSpan.FromSeconds(20), stop); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
        var tick = 0;
        do
        {
            try { await RunOnceAsync(receipts: tick++ % 20 == 0, stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Notification dispatch failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    public async Task RunOnceAsync(bool receipts, CancellationToken ct)
    {
        List<Guid> schools;
        using (var scope = services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var now = DateTime.UtcNow;
            schools = await db.NotificationLogs.IgnoreQueryFilters().Where(l => (l.Status == DeliveryStatus.Queued && (l.NextAttemptAt == null || l.NextAttemptAt <= now))
                    || (receipts && l.Status == DeliveryStatus.Sent && l.ReceiptCheckAt != null && l.ReceiptCheckAt <= now)).Select(l => l.SchoolId)
                .Union(db.Announcements.IgnoreQueryFilters().Where(a => a.Status == AnnouncementStatus.Scheduled && a.PublishAt <= now && !a.IsDeleted).Select(a => a.SchoolId))
                .Distinct().ToListAsync(ct);
        }
        foreach (var school in schools)
        {
            using var s = services.CreateScopeForSchool(school);
            try
            {
                await s.Get<AnnouncementService>().PublishDueAsync(ct);
                var dispatcher = s.Get<NotificationDispatcher>();
                for (var i = 0; i < 10; i++)
                {
                    var r = await dispatcher.RunAsync(200, ct);
                    if (r.Sent + r.Failed + r.Skipped + r.Retrying < 200) break;
                }
                if (receipts) await dispatcher.CheckReceiptsAsync(500, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Notification dispatch failed for school {School}", school); }
        }
    }
}
