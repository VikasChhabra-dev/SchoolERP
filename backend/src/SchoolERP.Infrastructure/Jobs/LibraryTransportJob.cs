using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Library;
using SchoolERP.Application.Transport;
using SchoolERP.Domain.Entities;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Infrastructure.Jobs;

/// <summary>
/// Once per school-local day after 7 am (checked every 30 minutes): library due/overdue reminders and expired holds,
/// transport document expiry alerts and GPS clean-up. A marker in school settings makes restarts safe.
/// </summary>
public sealed class LibraryTransportJob(IServiceProvider services, IConfiguration config, ILogger<LibraryTransportJob> log) : BackgroundService
{
    public const string LastRunKey = "library-transport.daily-run";

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!config.GetValue("Jobs:Enabled", true)) return;
        try { await Task.Delay(TimeSpan.FromMinutes(1), stop); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(30));
        do
        {
            try { await RunOnceAsync(false, stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Library/transport daily run failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    public async Task<int> RunOnceAsync(bool force, CancellationToken ct)
    {
        List<Guid> schools;
        using (var scope = services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            schools = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Schools.Select(s => s.Id).ToListAsync(ct);
        }
        var total = 0;
        foreach (var id in schools)
        {
            using var s = services.CreateScopeForSchool(id);
            var cal = s.Get<AttendanceCalendar>();
            var local = await cal.LocalNowAsync(ct);
            if (!force && local.Hour < 7) continue;
            var db = s.Get<AppDbContext>();
            var marker = LateFeeJob.Marker(DateOnly.FromDateTime(local));
            var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == LastRunKey, ct);
            if (!force && row?.Value == marker) continue;
            try
            {
                total += await s.Get<CirculationService>().DailyAsync(ct);
                total += await s.Get<TransportLiveService>().DailyAsync(ct);
            }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Daily run failed for school {School}", id); continue; }
            if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = LastRunKey, Value = marker }); else row.Value = marker;
            await db.SaveChangesAsync(ct);
        }
        return total;
    }
}
