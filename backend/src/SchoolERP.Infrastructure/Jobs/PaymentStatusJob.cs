using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Common;
using SchoolERP.Application.Fees;
using SchoolERP.Application.Payments;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Infrastructure.Jobs;

/// <summary>
/// Safety net for missed webhooks and closed browsers: every few minutes asks the gateway about online payments still open
/// (and refunds still processing) and records what it finds through the same settlement code. Closes checkouts older than a day.
/// </summary>
public sealed class PaymentStatusJob(IServiceProvider services, IConfiguration config, ILogger<PaymentStatusJob> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!config.GetValue("Jobs:Enabled", true)) return;
        try { await Task.Delay(TimeSpan.FromMinutes(1), stop); } catch (OperationCanceledException) { return; }
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try { await RunOnceAsync(stop); }
            catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "Payment status check failed"); }
        } while (await timer.WaitForNextTickAsync(stop));
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        List<Guid> schools;
        using (var scope = services.CreateScope())
        {
            scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var cut = DateTime.UtcNow.AddMinutes(-3);
            schools = await db.PaymentTransactions.IgnoreQueryFilters().Where(t => (t.Status == PaymentStatus.Initiated || t.Status == PaymentStatus.Pending) && t.CreatedAt < cut)
                .Select(t => t.SchoolId).Union(db.FeeRefunds.IgnoreQueryFilters().Where(r => r.Status == RefundStatus.Processing).Select(r => r.SchoolId))
                .Union(db.AdmissionFeePayments.IgnoreQueryFilters().Where(p => (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Pending) && p.CreatedAt < cut).Select(p => p.SchoolId))
                .Distinct().ToListAsync(ct);
        }
        foreach (var school in schools)
        {
            using var s = services.CreateScopeForSchool(school);
            var db = s.Get<AppDbContext>();
            var payments = s.Get<OnlinePaymentService>();
            var now = DateTime.UtcNow;
            var due = await db.PaymentTransactions.Where(t => (t.Status == PaymentStatus.Initiated || t.Status == PaymentStatus.Pending) && !t.GatewayOrderId.StartsWith("pending:")
                    && t.CreatedAt < now.AddMinutes(-3) && t.CreatedAt > now.AddDays(-1) && (t.LastCheckedAt == null || t.LastCheckedAt < now.AddMinutes(-5)))
                .OrderBy(t => t.CreatedAt).Select(t => t.Id).Take(200).ToListAsync(ct);
            foreach (var id in due)
                try { await payments.CheckForJobAsync(id, ct); } catch (AppException e) { log.LogWarning("Payment {Id}: {Message}", id, e.Message); }
            await payments.ExpireStaleAsync(ct);
            try { await s.Get<SchoolERP.Application.Admissions.AdmissionFeeService>().SweepAsync(ct); }
            catch (Exception e) when (e is AppException or GatewayException or HttpRequestException) { log.LogWarning("Admission fees: {Message}", e.Message); }
            var refunds = await db.FeeRefunds.Where(r => r.Status == RefundStatus.Processing).Select(r => r.Id).Take(100).ToListAsync(ct);
            foreach (var id in refunds)
                try { await s.Get<RefundService>().CheckGatewayAsync(id, ct); } catch (Exception e) when (e is AppException or GatewayException or HttpRequestException) { log.LogWarning("Refund {Id}: {Message}", id, e.Message); }
        }
    }
}
