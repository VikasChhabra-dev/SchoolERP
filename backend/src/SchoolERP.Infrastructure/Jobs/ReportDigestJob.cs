using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Reports;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Infrastructure.Jobs;

/// <summary>
/// Monday morning (school-local, after 8 am; checked hourly): the week's summary (the dashboard's numbers and alerts) to everyone with
/// reports.read, as a "reports" notice (in the app and by email by default; schools change the channels in notification settings).
/// A marker per ISO week makes restarts safe.
/// </summary>
public sealed class ReportDigestJob(IServiceProvider services, IConfiguration config, ILogger<ReportDigestJob> log) : BackgroundService
{
    public const string LastRunKey = "reports.weekly-digest";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!config.GetValue("Jobs:Enabled", true)) return;
        try { await Task.Delay(TimeSpan.FromMinutes(2), stop); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await RunOnceAsync(false, stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Weekly report digest failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    public static string WeekMarker(DateOnly d) => $"{System.Globalization.ISOWeek.GetYear(d.ToDateTime(TimeOnly.MinValue))}-W{System.Globalization.ISOWeek.GetWeekOfYear(d.ToDateTime(TimeOnly.MinValue)):00}";

    public async Task<int> RunOnceAsync(bool force, CancellationToken ct)
    {
        List<Guid> schools;
        using (var scope = services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            schools = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Schools.Where(s => s.IsActive).Select(s => s.Id).ToListAsync(ct);
        }
        var sent = 0;
        foreach (var id in schools)
        {
            using var s = services.CreateScopeForSchool(id);
            var local = await s.Get<AttendanceCalendar>().LocalNowAsync(ct);
            if (!force && (local.DayOfWeek != DayOfWeek.Monday || local.Hour < 8)) continue;
            var db = s.Get<AppDbContext>();
            var marker = System.Text.Json.JsonSerializer.Serialize(WeekMarker(DateOnly.FromDateTime(local)));   // settings values are JSON
            var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == LastRunKey, ct);
            if (!force && row?.Value == marker) continue;
            try
            {
                var users = await db.UserRoles.Where(r => r.User.IsActive && r.Role.RolePermissions.Any(p => p.Permission.Code == PermissionCatalog.Codes.ReportsRead))
                    .Select(r => r.UserId).Distinct().ToListAsync(ct);
                // The numbers are worked out as a school administrator would see them.
                var admin = await db.UserRoles.Where(r => r.User.IsActive && r.Role.RolePermissions.Any(p => p.Permission.Code == PermissionCatalog.Codes.SchoolManage))
                    .Select(r => (Guid?)r.UserId).FirstOrDefaultAsync(ct);
                if (admin is not null) s.Get<ExecutionContextOverride>().ActAs(admin);
                var (title, body) = await s.Get<DashboardService>().DigestAsync(ct);
                sent += await s.Get<NotificationQueue>().AddAsync(users, new Notice("REPORT_WEEKLY", title, body, $"साप्ताहिक सारांश · {local:dd MMM yyyy}", body, new { week = marker }),
                    NoticeOptions.Default, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Weekly digest failed for school {School}", id); continue; }
            if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = LastRunKey, Value = marker }); else row.Value = marker;
            await db.SaveChangesAsync(ct);
        }
        return sent;
    }
}
