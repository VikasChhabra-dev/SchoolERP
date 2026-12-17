using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Transport;

/// <summary>
/// GPS points from vehicle trackers, the live position for the website and apps, "bus is near your stop" alerts, and each
/// student's transport card. A position older than five minutes is shown as last seen, not live.
/// </summary>
public sealed class TransportLiveService(IAppDbContext db, TransportAccess access, TransportSettingsService settings, AttendanceCalendar calendar,
    NotificationQueue notices, FleetService fleet, IClock clock)
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    /// <summary>Stores points for a vehicle (already authenticated by device key) and sends approach alerts. Runs in the vehicle's school scope.</summary>
    public async Task<int> RecordAsync(Guid vehicleId, IReadOnlyList<GpsPing> pings, CancellationToken ct)
    {
        var v = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == vehicleId, ct) ?? throw new NotFoundException("Vehicle");
        var now = clock.UtcNow;
        var valid = pings.Where(p => p.Latitude is >= -90 and <= 90 && p.Longitude is >= -180 and <= 180 && (p.SpeedKmph is null or >= 0 and < 200))
            .Select(p => p with { RecordedAt = p.RecordedAt is { } t && t <= now.AddMinutes(1) && t > now.AddHours(-12) ? DateTime.SpecifyKind(t.ToUniversalTime(), DateTimeKind.Utc) : now })
            .OrderBy(p => p.RecordedAt).Take(200).ToList();
        if (valid.Count == 0) return 0;
        foreach (var p in valid)
            db.VehicleLocations.Add(new VehicleLocation { VehicleId = v.Id, RecordedAt = p.RecordedAt!.Value, Latitude = Math.Round(p.Latitude, 7), Longitude = Math.Round(p.Longitude, 7), SpeedKmph = p.SpeedKmph, Heading = p.Heading });
        var last = valid[^1];
        if (v.LastSeenAt is null || last.RecordedAt >= v.LastSeenAt)
        {
            v.LastLatitude = Math.Round(last.Latitude, 7); v.LastLongitude = Math.Round(last.Longitude, 7); v.LastSpeedKmph = last.SpeedKmph; v.LastSeenAt = last.RecordedAt;
        }
        await db.SaveChangesAsync(ct);
        await ApproachAlertsAsync(v, ct);
        return valid.Count;
    }

    /// <summary>
    /// Before noon the bus is on its pickup run, after noon its drop run. Each student whose stop is within the approach radius
    /// (and who rides that run) gets one alert per run per day.
    /// </summary>
    private async Task ApproachAlertsAsync(Vehicle v, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        if (!s.NotifyApproach || v.LastLatitude is null || v.LastLongitude is null || (v.LastSpeedKmph ?? 0) < 1) return;
        var local = await calendar.LocalNowAsync(ct);
        var today = DateOnly.FromDateTime(local);
        var pickupRun = local.Hour < 12;
        var stops = await db.TransportStops.AsNoTracking().Where(x => x.IsActive && x.Latitude != null && x.TransportRoute.VehicleId == v.Id && x.TransportRoute.IsActive)
            .Select(x => new { x.Id, x.Name, Lat = x.Latitude!.Value, Lng = x.Longitude!.Value, Route = x.TransportRoute.Name }).ToListAsync(ct);
        var near = stops.Where(x => TransportMath.DistanceMeters((double)v.LastLatitude, (double)v.LastLongitude, (double)x.Lat, (double)x.Lng) <= s.ApproachRadiusMeters).ToList();
        if (near.Count == 0) return;
        var ids = near.Select(n => n.Id).ToList();
        var riders = await db.StudentTransportMappings.AsNoTracking().Where(m => ids.Contains(m.TransportStopId) && m.FromDate <= today && (m.ToDate == null || m.ToDate >= today)
                && (pickupRun ? m.Direction != TransportDirection.Drop : m.Direction != TransportDirection.Pickup) && m.Student.Status == StudentStatus.Active)
            .Select(m => new { m.StudentId, m.TransportStopId, m.Student.FirstName }).ToListAsync(ct);
        foreach (var r in riders)
        {
            var stop = near.First(n => n.Id == r.TransportStopId);
            var meters = (int)TransportMath.DistanceMeters((double)v.LastLatitude, (double)v.LastLongitude, (double)stop.Lat, (double)stop.Lng);
            var eta = TransportMath.EtaMinutes(meters, v.LastSpeedKmph);
            var when = eta is null or <= 1 ? "now" : $"in about {eta} min";
            await notices.AddAsync(await notices.StudentAndParentUsersAsync([r.StudentId], ct), new Notice("BUS_APPROACHING",
                pickupRun ? "School bus is nearly here" : "School bus is on the way back",
                pickupRun ? $"{stop.Route} is near {stop.Name} — arriving {when}. Please have {r.FirstName} ready." : $"{stop.Route} will reach {stop.Name} {when} with {r.FirstName}.",
                pickupRun ? "स्कूल बस पहुँचने वाली है" : "स्कूल बस लौट रही है",
                pickupRun ? $"{stop.Route} {stop.Name} के पास है। कृपया {r.FirstName} को तैयार रखें।" : $"{stop.Route} {r.FirstName} के साथ {stop.Name} पहुँचने वाली है।",
                new { studentId = r.StudentId, day = today.DayNumber, run = pickupRun ? "pickup" : "drop" }), new NoticeOptions(null, true, true), ct);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<LiveBus?> LiveAsync(Guid? vehicleId, IReadOnlyList<(double Lat, double Lon, string Name)> stops, CancellationToken ct, bool trail = true)
    {
        if (vehicleId is null) return null;
        var v = await db.Vehicles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == vehicleId, ct);
        if (v?.LastSeenAt is null || v.LastLatitude is null || v.LastLongitude is null) return null;
        var stale = clock.UtcNow - v.LastSeenAt.Value > StaleAfter;
        var withCoords = stops.ToList();
        var idx = withCoords.Count == 0 ? (int?)null : TransportMath.NearestStop((double)v.LastLatitude, (double)v.LastLongitude, withCoords.Select(s => (s.Lat, s.Lon)).ToList());
        var points = trail
            ? await db.VehicleLocations.AsNoTracking().Where(l => l.VehicleId == v.Id && l.RecordedAt > v.LastSeenAt.Value.AddMinutes(-30)).OrderBy(l => l.RecordedAt)
                .Select(l => new LivePoint(l.Latitude, l.Longitude, l.RecordedAt)).Take(300).ToListAsync(ct)
            : [];
        return new LiveBus(v.Id, v.RegistrationNumber, v.LastLatitude.Value, v.LastLongitude.Value, v.LastSpeedKmph, v.LastSeenAt.Value, stale, idx, idx is { } i and >= 0 ? withCoords[i].Name : null, points);
    }

    public async Task<LiveBus?> RouteLiveAsync(Guid routeId, CancellationToken ct)
    {
        access.EnsureRead();
        var r = await db.TransportRoutes.AsNoTracking().FirstOrDefaultAsync(x => x.Id == routeId, ct) ?? throw new NotFoundException("Route");
        var stops = await StopsWithCoordsAsync(routeId, ct);
        return await LiveAsync(r.VehicleId, stops, ct);
    }

    private async Task<List<(double Lat, double Lon, string Name)>> StopsWithCoordsAsync(Guid routeId, CancellationToken ct) =>
        (await db.TransportStops.AsNoTracking().Where(s => s.TransportRouteId == routeId && s.IsActive && s.Latitude != null).OrderBy(s => s.Sequence)
            .Select(s => new { s.Latitude, s.Longitude, s.Name }).ToListAsync(ct)).Select(s => ((double)s.Latitude!, (double)s.Longitude!, s.Name)).ToList();

    /// <summary>The transport card for a student (themselves, or a parent's child).</summary>
    public async Task<MyTransport> ForStudentAsync(Guid? studentId, CancellationToken ct)
    {
        Guid sid;
        if (studentId is { } given)
        {
            if (!await access.CanSeeStudentAsync(given, ct)) throw new ForbiddenException();
            sid = given;
        }
        else sid = await db.Students.Where(s => s.UserId == access.UserId).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("Choose a child.");
        var student = await db.Students.AsNoTracking().Where(s => s.Id == sid).Select(s => new { s.FirstName, s.LastName }).FirstAsync(ct);
        var name = string.IsNullOrWhiteSpace(student.LastName) ? student.FirstName : $"{student.FirstName} {student.LastName}";
        var today = await calendar.TodayAsync(ct);
        var m = await db.StudentTransportMappings.AsNoTracking().Where(x => x.StudentId == sid && (x.ToDate == null || x.ToDate >= today))
            .OrderBy(x => x.FromDate).Include(x => x.TransportStop).ThenInclude(s => s.TransportRoute).ThenInclude(r => r!.Vehicle)
            .Include(x => x.TransportStop).ThenInclude(s => s.TransportRoute).ThenInclude(r => r!.Driver).FirstOrDefaultAsync(ct);
        if (m is null) return new MyTransport(sid, name, false, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, [], null, null, null, null);
        var route = m.TransportStop.TransportRoute;
        var stops = await db.TransportStops.AsNoTracking().Where(s => s.TransportRouteId == route.Id && s.IsActive).OrderBy(s => s.Sequence)
            .Select(s => new StopView(s.Id, s.Name, s.Landmark, s.Sequence, s.PickupTime, s.DropTime, s.Latitude, s.Longitude, s.MonthlyFee, 0)).ToListAsync(ct);
        var live = m.FromDate <= today ? await LiveAsync(route.VehicleId, stops.Where(s => s.Latitude != null).Select(s => ((double)s.Latitude!, (double)s.Longitude!, s.Name)).ToList(), ct, trail: false) : null;
        int? distance = null, eta = null;
        if (live is not null && m.TransportStop.Latitude is { } la && m.TransportStop.Longitude is { } lo)
        {
            distance = (int)TransportMath.DistanceMeters((double)live.Latitude, (double)live.Longitude, (double)la, (double)lo);
            eta = live.Stale ? null : TransportMath.EtaMinutes(distance.Value, live.SpeedKmph);
        }
        return new MyTransport(sid, name, true, route.Name, m.TransportStop.Name, m.TransportStop.Landmark, m.Direction, m.TransportStop.PickupTime, m.TransportStop.DropTime,
            m.TransportStop.MonthlyFee, m.FromDate, m.ToDate, route.Vehicle?.RegistrationNumber, route.Vehicle?.VehicleType, route.Driver?.FullName, route.Driver?.Mobile,
            route.Driver?.AttendantName, route.Driver?.AttendantMobile, stops, m.TransportStopId, live, distance, eta);
    }

    /// <summary>Daily: tells transport managers about documents expiring (30, 7, 1 days before and on expiry) and prunes old GPS points.</summary>
    public async Task<int> DailyAsync(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var today = await calendar.TodayAsync(ct);
        await db.VehicleLocations.Where(l => l.RecordedAt < clock.UtcNow.AddDays(-s.GpsRetentionDays)).ExecuteDeleteAsync(ct);
        var managers = await db.UserRoles.Where(r => r.User.IsActive && r.Role.RolePermissions.Any(p => p.Permission.Code == PermissionCatalog.Codes.TransportManage))
            .Select(r => r.UserId).Distinct().ToListAsync(ct);
        var count = 0;
        foreach (var a in await fleet.AlertsListAsync(ct))
        {
            if (a.DaysLeft is not (30 or 7 or 1 or 0) && !(a.DaysLeft < 0 && a.DaysLeft % 7 == 0)) continue;
            var text = a.DaysLeft >= 0 ? $"{a.Document} of {a.Name} expires on {a.ValidTill:dd MMM yyyy}." : $"{a.Document} of {a.Name} expired on {a.ValidTill:dd MMM yyyy}.";
            count += await notices.AddAsync(managers, new Notice("TRANSPORT_DOCUMENT", "Transport document expiring", text, "परिवहन दस्तावेज़ की वैधता", text,
                new { a.Kind, a.Id, a.Document, day = today.DayNumber }), NoticeOptions.Default, ct);
        }
        await db.SaveChangesAsync(ct);
        return count;
    }

    /// <summary>Points along a route's stops for the development GPS simulator (≈ every 150 m).</summary>
    public static IReadOnlyList<(double Lat, double Lon)> SimulatedPath(IReadOnlyList<(double Lat, double Lon)> stops)
    {
        var path = new List<(double, double)>();
        for (var i = 0; i + 1 < stops.Count; i++)
        {
            var d = TransportMath.DistanceMeters(stops[i].Lat, stops[i].Lon, stops[i + 1].Lat, stops[i + 1].Lon);
            var n = Math.Max(1, (int)(d / 150));
            for (var k = 0; k < n; k++) path.Add((stops[i].Lat + (stops[i + 1].Lat - stops[i].Lat) * k / n, stops[i].Lon + (stops[i + 1].Lon - stops[i].Lon) * k / n));
        }
        if (stops.Count > 0) path.Add(stops[^1]);
        return path;
    }
}
