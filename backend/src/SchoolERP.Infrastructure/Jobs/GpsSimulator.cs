using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SchoolERP.Application.Transport;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Infrastructure.Jobs;

/// <summary>
/// Development only (Transport:Simulator:Enabled): drives a route's vehicle along its stops, posting a GPS point every
/// few seconds through the same code path as a real tracker, so live tracking and approach alerts can be tried without hardware.
/// </summary>
public sealed class GpsSimulator(IServiceProvider services, IConfiguration config, ILogger<GpsSimulator> log) : BackgroundService
{
    private sealed record Trip(Guid SchoolId, Guid VehicleId, IReadOnlyList<(double Lat, double Lon)> Path) { public int Index; }
    private readonly ConcurrentDictionary<Guid, Trip> _trips = new();

    public bool Enabled => config.GetValue("Transport:Simulator:Enabled", false);
    public int TickSeconds => Math.Max(1, config.GetValue("Transport:Simulator:TickSeconds", 4));

    /// <summary>Starts (or restarts) a simulated run of the route's vehicle. Returns the number of points.</summary>
    public async Task<int> StartAsync(Guid schoolId, Guid routeId, CancellationToken ct)
    {
        if (!Enabled) throw new Application.Common.BusinessRuleException("The GPS simulator is only available on a development server.");
        using var s = services.CreateScopeForSchool(schoolId);
        var db = s.Get<AppDbContext>();
        var route = await db.TransportRoutes.AsNoTracking().FirstOrDefaultAsync(r => r.Id == routeId, ct) ?? throw new Application.Common.NotFoundException("Route");
        if (route.VehicleId is null) throw new Application.Common.BusinessRuleException("Give the route a vehicle first.");
        var stops = (await db.TransportStops.AsNoTracking().Where(x => x.TransportRouteId == routeId && x.IsActive && x.Latitude != null).OrderBy(x => x.Sequence)
            .Select(x => new { x.Latitude, x.Longitude }).ToListAsync(ct)).Select(x => ((double)x.Latitude!, (double)x.Longitude!)).ToList();
        if (stops.Count < 2) throw new Application.Common.BusinessRuleException("At least two stops need map coordinates.");
        var path = TransportLiveService.SimulatedPath(stops);
        _trips[route.VehicleId.Value] = new Trip(schoolId, route.VehicleId.Value, path);
        return path.Count;
    }

    public bool IsRunning(Guid vehicleId) => _trips.ContainsKey(vehicleId);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        if (!Enabled) return;
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(TickSeconds));
        while (await timer.WaitForNextTickAsync(stop))
        {
            foreach (var trip in _trips.Values.ToList())
            {
                try
                {
                    var (lat, lon) = trip.Path[trip.Index];
                    using var s = services.CreateScopeForSchool(trip.SchoolId);
                    await s.Get<TransportLiveService>().RecordAsync(trip.VehicleId, [new GpsPing((decimal)lat, (decimal)lon, trip.Index + 1 < trip.Path.Count ? 28 : 0, null, null)], stop);
                    trip.Index++;
                    if (trip.Index >= trip.Path.Count) _trips.TryRemove(trip.VehicleId, out _);
                }
                catch (Exception e) when (e is not OperationCanceledException) { log.LogWarning(e, "GPS simulator tick failed"); _trips.TryRemove(trip.VehicleId, out _); }
            }
        }
    }
}
