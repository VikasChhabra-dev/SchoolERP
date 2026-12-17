using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Domain.Entities;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Infrastructure.Jobs;

/// <summary>
/// Once per school-local day (checked hourly), brings every school's late fees up to date. Only differences are posted to
/// the ledger, so a re-run or a restart never charges twice. Turn off with Jobs:Enabled=false (tests) or per school in
/// fee settings (automatic late fees).
/// </summary>
public sealed class LateFeeJob(IServiceProvider services, IConfiguration config, ILogger<LateFeeJob> log) : BackgroundService
{
    public const string LastRunKey = "fees.late-fee-run";

    /// <summary>School settings hold JSON, so the run date is stored as a JSON string.</summary>
    public static string Marker(DateOnly day) => System.Text.Json.JsonSerializer.Serialize(day.ToString("yyyy-MM-dd"));

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!config.GetValue("Jobs:Enabled", true)) return;
        try { await Task.Delay(TimeSpan.FromMinutes(2), stop); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        do
        {
            try { await RunOnceAsync(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Late-fee run failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    public async Task<int> RunOnceAsync(CancellationToken ct)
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
            if (!(await s.Get<FeeSettingsService>().GetAsync(ct)).AutomaticLateFees) continue;
            var db = s.Get<AppDbContext>();
            var today = Marker(await s.Get<AttendanceCalendar>().TodayAsync(ct));
            var marker = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == LastRunKey, ct);
            if (marker?.Value == today) continue;
            var changed = await s.Get<DemandEngine>().ApplyLateFeesAsync(null, ct);
            if (marker is null) db.SchoolSettings.Add(new SchoolSetting { Key = LastRunKey, Value = today });
            else marker.Value = today;
            await db.SaveChangesAsync(ct);
            total += changed;
            if (changed > 0) log.LogInformation("Late fees updated on {Count} dues for school {School}", changed, id);
        }
        return total;
    }
}
