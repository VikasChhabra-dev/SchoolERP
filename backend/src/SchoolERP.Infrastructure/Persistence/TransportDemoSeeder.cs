using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Transport;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Infrastructure.Persistence;

/// <summary>
/// Demo transport around Zirakpur: three buses and a spare van (one insurance due soon, one PUC lapsed), three drivers with
/// attendants (one licence expiring), three routes with real-looking stops, coordinates and stop fees, June not charged,
/// and about a third of the students riding (Aarav and Diya on Route 3). Written through the real services, so transport
/// dues come from the stops. Called from the fee seeder, after dues are generated and before collections.
/// </summary>
internal static class TransportDemoSeeder
{
    // Demo Public School, Sector 20, Zirakpur (approx.).
    public const double SchoolLat = 30.6430, SchoolLng = 76.8180;

    private static readonly (string Name, string Code, string Vehicle, (string Stop, string? Landmark, double Lat, double Lng, string Pickup, string Drop, decimal Fee)[] Stops)[] Routes =
    [
        ("Route 1 · Dhakoli & Peer Muchalla", "R1", "PB 65 AB 1234",
        [
            ("Peer Muchalla", "Sector 20 gate", 30.6688, 76.8478, "07:05", "14:55", 1600m),
            ("Adarsh Nagar", "Gurudwara", 30.6642, 76.8395, "07:12", "14:48", 1500m),
            ("Dhakoli Village", "Bus stand", 30.6597, 76.8322, "07:18", "14:42", 1400m),
            ("Dhakoli Main Market", "Kalgidhar Enclave", 30.6553, 76.8261, "07:24", "14:36", 1200m),
            ("Singhpura Chowk", null, 30.6497, 76.8216, "07:30", "14:30", 1000m),
        ]),
        ("Route 2 · Baltana & VIP Road", "R2", "PB 65 AC 4521",
        [
            ("Baltana Market", "Near Shiv Mandir", 30.6713, 76.8121, "07:00", "14:58", 1500m),
            ("Highland Marg", "Motiaz Royal Citi", 30.6618, 76.8082, "07:09", "14:50", 1400m),
            ("VIP Road · Maya Garden", "Maya Garden City", 30.6545, 76.8113, "07:17", "14:42", 1200m),
            ("VIP Road · Metro Mall", null, 30.6493, 76.8139, "07:24", "14:35", 1000m),
        ]),
        ("Route 3 · Lohgarh & Patiala Road", "R3", "PB 70 C 9081",
        [
            ("Lohgarh", "Lohgarh Road crossing", 30.6235, 76.8352, "07:02", "14:57", 1500m),
            ("Bhabat", "Bhabat Road", 30.6262, 76.8058, "07:10", "14:49", 1400m),
            ("Green Enclave", "Patiala Road", 30.6318, 76.8240, "07:18", "14:41", 1200m),
            ("Gazipur", "Gazipur Road", 30.6370, 76.8301, "07:25", "14:34", 1000m),
        ]),
    ];

    public static async Task SetupAsync(ScopeExtensions.SchoolScope scope, Guid transportManager, DateOnly today, CancellationToken ct)
    {
        var ctx = scope.Get<ExecutionContextOverride>();
        ctx.ActAs(transportManager);
        var fleet = scope.Get<FleetService>();
        var routes = scope.Get<RouteService>();
        await scope.Get<TransportSettingsService>().SaveAsync(TransportSettings.Default with { SkipMonths = [6] }, ct);

        var vehicles = new Dictionary<string, Guid>();
        foreach (var (reg, type, model, cap, fitness, insurance, puc, permit, gps) in new (string, string, string, int, int, int, int, int, string?)[]
                 {
                     ("PB 65 AB 1234", "Bus", "Tata Starbus 41", 40, 220, 160, 75, 300, "DEMO-GPS-0001"),
                     ("PB 65 AC 4521", "Bus", "Ashok Leyland Sunshine 32", 32, 180, 21, 40, 260, "DEMO-GPS-0002"),
                     ("PB 70 C 9081", "Bus", "Eicher Skyline 26", 26, 140, 200, -9, 190, null),
                     ("CH 01 TA 7788", "Van", "Force Traveller 14", 14, 90, 120, 60, 150, null),
                 })
        {
            var v = await fleet.SaveVehicleAsync(null, new SaveVehicleRequest(reg, type, model, cap, today.AddDays(fitness), today.AddDays(insurance), today.AddDays(puc), today.AddDays(permit), gps, true), ct);
            vehicles[reg] = v.Id;
        }
        // Known demo tracker keys (development only) so the GPS endpoint can be tried with curl.
        var db = scope.Get<AppDbContext>();
        foreach (var v in await db.Vehicles.Where(v => v.GpsDeviceId != null).ToListAsync(ct)) v.GpsKeyHash = TransportDocs.Hash($"demo-key-{v.GpsDeviceId}");
        await db.SaveChangesAsync(ct);

        var drivers = new List<Guid>();
        foreach (var (name, mobile, lic, days, att, attMobile, verified) in new[]
                 {
                     ("Harjinder Singh", "9876501101", "PB6520110012345", 900, "Kamla Devi", "9876501201", true),
                     ("Ramesh Kumar", "9876501102", "PB6519980045678", 25, "Sunita Rani", "9876501202", true),
                     ("Balwinder Singh", "9876501103", "PB7020150078901", 600, "Meena Kumari", "9876501203", false),
                 })
            drivers.Add((await fleet.SaveDriverAsync(null, new SaveDriverRequest(name, mobile, lic, today.AddDays(days), att, attMobile, verified, true), ct)).Id);

        for (var i = 0; i < Routes.Length; i++)
        {
            var (name, code, reg, stops) = Routes[i];
            var r = await routes.SaveRouteAsync(null, new SaveRouteRequest(name, code, vehicles[reg], drivers[i], true), ct);
            foreach (var s in stops)
                await routes.SaveStopAsync(r.Id, null, new SaveStopRequest(s.Stop, s.Landmark, null, TimeOnly.Parse(s.Pickup), TimeOnly.Parse(s.Drop), (decimal)s.Lat, (decimal)s.Lng, s.Fee), ct);
        }
        ctx.ActAs(null);
    }

    /// <summary>Assigns riders from the session start (or admission), spread over the stops; a few ride one way only.</summary>
    public static async Task AssignAsync(ScopeExtensions.SchoolScope scope, Guid transportManager, IReadOnlyList<Guid> students, Guid aarav, Guid diya, CancellationToken ct)
    {
        var ctx = scope.Get<ExecutionContextOverride>();
        ctx.ActAs(transportManager);
        var db = scope.Get<AppDbContext>();
        var routes = scope.Get<RouteService>();
        var session = await db.AcademicSessions.FirstAsync(s => s.IsCurrent, ct);
        var stops = await db.TransportStops.OrderBy(s => s.TransportRoute.Code).ThenBy(s => s.Sequence).Select(s => new { s.Id, s.TransportRoute.Code, s.Name }).ToListAsync(ct);
        var admitted = await db.Students.Where(s => students.Contains(s.Id) || s.Id == aarav || s.Id == diya).ToDictionaryAsync(s => s.Id, s => s.AdmissionDate, ct);
        DateOnly From(Guid id) => admitted[id] > session.StartDate ? admitted[id] : session.StartDate;

        var greenEnclave = stops.First(s => s.Code == "R3" && s.Name == "Green Enclave").Id;
        await routes.AssignAsync(new AssignTransportRequest(aarav, greenEnclave, TransportDirection.Both, From(aarav), null), ct);
        await routes.AssignAsync(new AssignTransportRequest(diya, greenEnclave, TransportDirection.Both, From(diya), "Sibling of Aarav"), ct);
        var others = stops.Where(s => s.Id != greenEnclave).ToList();
        var n = 0;
        foreach (var sid in students.Where(s => s != aarav && s != diya))
        {
            var stop = others[n % others.Count];
            var dir = n % 11 == 4 ? TransportDirection.Pickup : n % 11 == 8 ? TransportDirection.Drop : TransportDirection.Both;
            await routes.AssignAsync(new AssignTransportRequest(sid, stop.Id, dir, From(sid), dir == TransportDirection.Pickup ? "Picked up by parent after school" : dir == TransportDirection.Drop ? "Dropped by parent in the morning" : null), ct);
            n++;
        }
        ctx.ActAs(null);
    }

    /// <summary>Later in the session: one family moves house (new stop from 1 November); one student stops using transport after December.</summary>
    public static async Task LaterAsync(ScopeExtensions.SchoolScope scope, Guid transportManager, CancellationToken ct)
    {
        var ctx = scope.Get<ExecutionContextOverride>();
        ctx.ActAs(transportManager);
        var db = scope.Get<AppDbContext>();
        var routes = scope.Get<RouteService>();
        var riders = await db.StudentTransportMappings.Where(m => m.ToDate == null && m.TransportStop.TransportRoute.Code == "R1" && m.Direction == TransportDirection.Both)
            .OrderBy(m => m.Student.FirstName).Select(m => new { m.Id, m.StudentId, m.TransportStop.MonthlyFee, m.TransportStopId }).Take(2).ToListAsync(ct);
        if (riders.Count < 2) { ctx.ActAs(null); return; }
        var sameFee = await db.TransportStops.Where(s => s.MonthlyFee == riders[0].MonthlyFee && s.Id != riders[0].TransportStopId && s.TransportRoute.Code == "R2").Select(s => s.Id).FirstOrDefaultAsync(ct);
        if (sameFee != Guid.Empty)
            await routes.AssignAsync(new AssignTransportRequest(riders[0].StudentId, sameFee, TransportDirection.Both, new DateOnly(2026, 11, 1), "Moved to Baltana"), ct);
        await routes.EndAsync(riders[1].Id, new EndTransportRequest(new DateOnly(2026, 12, 31), "Family bought a car; parents will drop"), ct);
        ctx.ActAs(null);
    }

    /// <summary>Route 1's bus was last seen at the school this afternoon (live positions come from the GPS simulator or a tracker).</summary>
    public static async Task LastSeenAsync(ScopeExtensions.SchoolScope scope, CancellationToken ct)
    {
        var db = scope.Get<AppDbContext>();
        var v = await db.Vehicles.FirstOrDefaultAsync(x => x.RegistrationNumber == "PB 65 AB 1234", ct);
        if (v is null) return;
        var at = DateTime.UtcNow.AddHours(-3);
        db.VehicleLocations.Add(new VehicleLocation { VehicleId = v.Id, RecordedAt = at, Latitude = (decimal)SchoolLat, Longitude = (decimal)SchoolLng, SpeedKmph = 0 });
        v.LastLatitude = (decimal)SchoolLat; v.LastLongitude = (decimal)SchoolLng; v.LastSpeedKmph = 0; v.LastSeenAt = at;
        await db.SaveChangesAsync(ct);
    }
}
