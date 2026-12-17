using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Fees;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Transport;

public sealed record RouteSheet(string Route, string? Vehicle, string? Driver, string? DriverMobile, string? Attendant, string? AttendantMobile, DateOnly Date,
    IReadOnlyList<RouteSheetStop> Stops, int Capacity);
public sealed record RouteSheetStop(int Sequence, string Name, string? Landmark, TimeOnly Pickup, TimeOnly Drop, IReadOnlyList<RouteSheetRider> Riders);
public sealed record RouteSheetRider(string Student, string? Class, string Direction, string? Parent, string? Mobile);

public interface IRouteSheetPdf
{
    byte[] Render(RouteSheet sheet, SchoolHeader school);
}

/// <summary>Routes, stops, who rides where (with capacity and fee links), route sheets and the transport overview.</summary>
public sealed class RouteService(IAppDbContext db, TransportAccess access, TransportSettingsService settings, AttendanceCalendar calendar, ModuleFeeLink fees,
    NotificationQueue notices, FleetService fleet, IValidator<SaveRouteRequest> routeValidator, IValidator<SaveStopRequest> stopValidator,
    ISpreadsheet sheets, IRouteSheetPdf pdf, SchoolHeaderProvider header, IClock clock)
{
    private static IQueryable<StudentTransportMapping> ActiveOn(IQueryable<StudentTransportMapping> q, DateOnly day) =>
        q.Where(m => m.FromDate <= day && (m.ToDate == null || m.ToDate >= day));

    /// <summary>
    /// The most students on a vehicle at once from today on: the larger of pickup and drop riders, checked on every start date.
    /// Optionally leaves out one student's assignments and adds a planned one (to check before saving).
    /// </summary>
    public static async Task<int> PeakLoadAsync(IAppDbContext db, Guid vehicleId, CancellationToken ct, Guid? extraRoute = null, Guid? excludeStudent = null,
        (Guid RouteId, TransportDirection Direction, DateOnly From)? planned = null)
    {
        var routes = await db.TransportRoutes.Where(r => r.VehicleId == vehicleId && r.IsActive).Select(r => r.Id).ToListAsync(ct);
        if (extraRoute is { } x && !routes.Contains(x)) routes.Add(x);
        if (planned is { } p0 && !routes.Contains(p0.RouteId)) return 0;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var maps = (await db.StudentTransportMappings.Where(m => routes.Contains(m.TransportStop.TransportRouteId) && (m.ToDate == null || m.ToDate >= today) && m.StudentId != excludeStudent)
            .Select(m => new { m.Direction, m.FromDate, m.ToDate }).ToListAsync(ct))
            .Select(m => (m.Direction, m.FromDate, m.ToDate)).ToList();
        if (planned is { } p) maps.Add((p.Direction, p.From, null));
        var max = 0;
        foreach (var day in maps.Select(m => m.FromDate < today ? today : m.FromDate).Append(today).Distinct())
        {
            var on = maps.Where(m => m.FromDate <= day && (m.ToDate == null || m.ToDate >= day)).ToList();
            max = Math.Max(max, Math.Max(on.Count(m => m.Direction != TransportDirection.Drop), on.Count(m => m.Direction != TransportDirection.Pickup)));
        }
        return max;
    }

    // ---------------- routes ----------------

    public async Task<IReadOnlyList<RouteListItem>> RoutesAsync(CancellationToken ct)
    {
        access.EnsureRead();
        var today = await calendar.TodayAsync(ct);
        var alerts = await fleet.AlertsListAsync(ct);
        var routes = await db.TransportRoutes.AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.Code, r.VehicleId, Vehicle = r.Vehicle == null ? null : r.Vehicle.RegistrationNumber, Capacity = r.Vehicle == null ? 0 : r.Vehicle.Capacity,
                LastSeen = r.Vehicle == null ? null : r.Vehicle.LastSeenAt, r.DriverId, Driver = r.Driver == null ? null : r.Driver.FullName, DriverMobile = r.Driver == null ? null : r.Driver.Mobile,
                r.IsActive, Stops = r.Stops.Count(s => s.IsActive), MinFee = r.Stops.Where(s => s.IsActive).Min(s => (decimal?)s.MonthlyFee), MaxFee = r.Stops.Where(s => s.IsActive).Max(s => (decimal?)s.MonthlyFee) })
            .ToListAsync(ct);
        var riders = await ActiveOn(db.StudentTransportMappings.AsNoTracking(), today).Select(m => new { m.TransportStop.TransportRouteId, m.Direction }).ToListAsync(ct);
        return routes.Select(r =>
        {
            var on = riders.Where(x => x.TransportRouteId == r.Id).ToList();
            var peak = Math.Max(on.Count(m => m.Direction != TransportDirection.Drop), on.Count(m => m.Direction != TransportDirection.Pickup));
            var routeAlerts = alerts.Count(a => (a.Kind == "vehicle" && a.Id == r.VehicleId) || (a.Kind == "driver" && a.Id == r.DriverId));
            return new RouteListItem(r.Id, r.Name, r.Code, r.VehicleId, r.Vehicle, r.Capacity, r.DriverId, r.Driver, r.DriverMobile, r.Stops, on.Count, peak, r.MinFee, r.MaxFee, r.IsActive, r.LastSeen, routeAlerts);
        }).ToList();
    }

    public async Task<RouteDetail> RouteAsync(Guid id, CancellationToken ct, LiveBus? live = null)
    {
        access.EnsureRead();
        var today = await calendar.TodayAsync(ct);
        var r = await db.TransportRoutes.AsNoTracking().Include(x => x.Vehicle).Include(x => x.Driver).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Route");
        var stops = await db.TransportStops.AsNoTracking().Where(s => s.TransportRouteId == id && s.IsActive).OrderBy(s => s.Sequence).ToListAsync(ct);
        var riders = await RidersAsync(new RiderQuery { RouteId = id }, ct, skipCheck: true);
        var current = riders.Where(x => x.FromDate <= today && (x.ToDate == null || x.ToDate >= today)).ToList();
        var views = stops.Select(s => new StopView(s.Id, s.Name, s.Landmark, s.Sequence, s.PickupTime, s.DropTime, s.Latitude, s.Longitude, s.MonthlyFee, current.Count(x => x.StopId == s.Id))).ToList();
        return new RouteDetail(r.Id, r.Name, r.Code, r.VehicleId, r.Vehicle?.RegistrationNumber, r.Vehicle?.Capacity ?? 0, r.DriverId, r.Driver?.FullName, r.Driver?.Mobile,
            r.Driver?.AttendantName, r.Driver?.AttendantMobile, r.IsActive, views, access.CanManage || await access.OfficeWideAsync(ct) ? riders : [],
            current.Count(x => x.Direction != TransportDirection.Drop), current.Count(x => x.Direction != TransportDirection.Pickup), live);
    }

    public async Task<RouteDetail> SaveRouteAsync(Guid? id, SaveRouteRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await routeValidator.ValidateAndThrowAsync(req, ct);
        var name = req.Name.Trim();
        if (await db.TransportRoutes.AnyAsync(r => r.Name == name && r.Id != id, ct)) throw new BusinessRuleException("A route with that name already exists.");
        var r = id is null ? new TransportRoute() : await db.TransportRoutes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Route");
        if (req.VehicleId is { } vid)
        {
            var v = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == vid, ct) ?? throw new NotFoundException("Vehicle");
            if (!v.IsActive) throw new BusinessRuleException("That vehicle is marked inactive.");
            if (id is not null && vid != r.VehicleId)
            {
                var load = await PeakLoadAsync(db, vid, ct, id);
                if (load > v.Capacity) throw new BusinessRuleException($"{v.RegistrationNumber} seats {v.Capacity}; with this route it would carry {load} at once.");
            }
        }
        if (req.DriverId is { } did && !await db.Drivers.AnyAsync(d => d.Id == did && d.IsActive, ct)) throw new BusinessRuleException("Choose an active driver.");
        var today = await calendar.TodayAsync(ct);
        if (!req.IsActive && id is not null && await db.StudentTransportMappings.AnyAsync(m => m.TransportStop.TransportRouteId == id && (m.ToDate == null || m.ToDate >= today), ct))
            throw new BusinessRuleException("Students ride this route. Move them to another route first.");
        if (id is null) db.TransportRoutes.Add(r);
        r.Name = name; r.Code = string.IsNullOrWhiteSpace(req.Code) ? null : req.Code.Trim().ToUpperInvariant(); r.VehicleId = req.VehicleId; r.DriverId = req.DriverId; r.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return await RouteAsync(r.Id, ct);
    }

    public async Task DeleteRouteAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var r = await db.TransportRoutes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Route");
        if (await db.StudentTransportMappings.AnyAsync(m => m.TransportStop.TransportRouteId == id, ct)) throw new BusinessRuleException("Students have used this route. Mark it inactive instead.");
        db.TransportStops.RemoveRange(await db.TransportStops.Where(s => s.TransportRouteId == id).ToListAsync(ct));
        db.TransportRoutes.Remove(r);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- stops ----------------

    public async Task<RouteDetail> SaveStopAsync(Guid routeId, Guid? stopId, SaveStopRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await stopValidator.ValidateAndThrowAsync(req, ct);
        if (!await db.TransportRoutes.AnyAsync(r => r.Id == routeId, ct)) throw new NotFoundException("Route");
        var stops = await db.TransportStops.Where(s => s.TransportRouteId == routeId && s.IsActive).OrderBy(s => s.Sequence).ToListAsync(ct);
        var s = stopId is null ? new TransportStop { TransportRouteId = routeId } : stops.FirstOrDefault(x => x.Id == stopId) ?? throw new NotFoundException("Stop");
        if (stops.Any(x => x.Id != s.Id && string.Equals(x.Name, req.Name.Trim(), StringComparison.OrdinalIgnoreCase))) throw new BusinessRuleException("This route already has a stop with that name.");
        var feeChanged = stopId is not null && s.MonthlyFee != req.MonthlyFee;
        s.Name = req.Name.Trim(); s.Landmark = string.IsNullOrWhiteSpace(req.Landmark) ? null : req.Landmark.Trim();
        s.PickupTime = req.PickupTime; s.DropTime = req.DropTime; s.Latitude = req.Latitude; s.Longitude = req.Longitude; s.MonthlyFee = req.MonthlyFee;
        if (stopId is null) { db.TransportStops.Add(s); stops.Add(s); }
        // Place it at the requested position and renumber 1..n.
        var target = Math.Clamp(req.Sequence ?? (stopId is null ? stops.Count : s.Sequence), 1, stops.Count);
        stops.Remove(s);
        stops.Insert(target - 1, s);
        for (var i = 0; i < stops.Count; i++) stops[i].Sequence = i + 1;
        await db.SaveChangesAsync(ct);
        if (feeChanged) await RecalculateRidersAsync(db.StudentTransportMappings.Where(m => m.TransportStopId == s.Id), ct);
        return await RouteAsync(routeId, ct);
    }

    public async Task<RouteDetail> ReorderStopsAsync(Guid routeId, ReorderStopsRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var stops = await db.TransportStops.Where(s => s.TransportRouteId == routeId && s.IsActive).ToListAsync(ct);
        if (req.StopIds.Count != stops.Count || req.StopIds.Distinct().Count() != stops.Count || stops.Any(s => !req.StopIds.Contains(s.Id)))
            throw new BusinessRuleException("List every stop of the route once.");
        for (var i = 0; i < req.StopIds.Count; i++) stops.First(s => s.Id == req.StopIds[i]).Sequence = i + 1;
        await db.SaveChangesAsync(ct);
        return await RouteAsync(routeId, ct);
    }

    public async Task<RouteDetail> DeleteStopAsync(Guid routeId, Guid stopId, CancellationToken ct)
    {
        access.EnsureManage();
        var s = await db.TransportStops.FirstOrDefaultAsync(x => x.Id == stopId && x.TransportRouteId == routeId, ct) ?? throw new NotFoundException("Stop");
        var today = await calendar.TodayAsync(ct);
        if (await db.StudentTransportMappings.AnyAsync(m => m.TransportStopId == stopId && (m.ToDate == null || m.ToDate >= today), ct))
            throw new BusinessRuleException("Students use this stop. Move them to another stop first.");
        if (await db.StudentTransportMappings.AnyAsync(m => m.TransportStopId == stopId, ct)) s.IsActive = false; else db.TransportStops.Remove(s);
        var rest = await db.TransportStops.Where(x => x.TransportRouteId == routeId && x.IsActive && x.Id != stopId).OrderBy(x => x.Sequence).ToListAsync(ct);
        for (var i = 0; i < rest.Count; i++) rest[i].Sequence = i + 1;
        await db.SaveChangesAsync(ct);
        return await RouteAsync(routeId, ct);
    }

    // ---------------- riders ----------------

    public async Task<IReadOnlyList<RiderRow>> RidersAsync(RiderQuery q, CancellationToken ct, bool skipCheck = false)
    {
        if (!skipCheck && !(access.CanManage || await access.OfficeWideAsync(ct))) throw new ForbiddenException();
        var today = await calendar.TodayAsync(ct);
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var m = db.StudentTransportMappings.AsNoTracking().Where(x => x.AcademicSessionId == session);
        if (!q.IncludeEnded) m = m.Where(x => x.ToDate == null || x.ToDate >= today);
        if (q.RouteId is { } r) m = m.Where(x => x.TransportStop.TransportRouteId == r);
        if (q.StopId is { } st) m = m.Where(x => x.TransportStopId == st);
        if (q.ClassId is { } c) m = m.Where(x => db.StudentEnrollments.Any(e => e.StudentId == x.StudentId && e.IsCurrent && e.Section.ClassId == c));
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var t = q.Search.Trim().ToLower();
            m = m.Where(x => (x.Student.FirstName + " " + (x.Student.LastName ?? "")).ToLower().Contains(t) || x.Student.AdmissionNumber.ToLower() == t);
        }
        var rows = await m.OrderBy(x => x.TransportStop.TransportRoute.Name).ThenBy(x => x.TransportStop.Sequence).ThenBy(x => x.Student.FirstName)
            .Select(x => new
            {
                x.Id, x.StudentId, x.Student.FirstName, x.Student.LastName, x.Student.AdmissionNumber, x.TransportStopId, Stop = x.TransportStop.Name, x.TransportStop.TransportRouteId,
                Route = x.TransportStop.TransportRoute.Name, x.Direction, x.FromDate, x.ToDate, x.TransportStop.MonthlyFee, x.Notes,
                Class = db.StudentEnrollments.Where(e => e.StudentId == x.StudentId && e.IsCurrent).Select(e => e.Section.Class.Name + " " + e.Section.Name).FirstOrDefault(),
                Parent = db.ParentStudentMappings.Where(p => p.StudentId == x.StudentId).OrderByDescending(p => p.IsPrimaryContact).Select(p => new { p.Parent.FullName, p.Parent.Mobile }).FirstOrDefault()
            }).ToListAsync(ct);
        return rows.Select(x => new RiderRow(x.Id, x.StudentId, string.IsNullOrWhiteSpace(x.LastName) ? x.FirstName : $"{x.FirstName} {x.LastName}", x.Class, x.AdmissionNumber,
            x.TransportStopId, x.Stop, x.TransportRouteId, x.Route, x.Direction, x.FromDate, x.ToDate, x.Parent?.FullName, x.Parent?.Mobile, x.MonthlyFee, x.Notes)).ToList();
    }

    /// <summary>Students to pick from when assigning: by name, admission number or class, with whether they pay the transport head and their current stop.</summary>
    public async Task<IReadOnlyList<TransportCandidate>> CandidatesAsync(string? search, Guid? classId, CancellationToken ct)
    {
        access.EnsureManage();
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var e = db.StudentEnrollments.AsNoTracking().Where(x => x.IsCurrent && x.AcademicSessionId == session && x.Student.Status == StudentStatus.Active);
        if (classId is { } c) e = e.Where(x => x.Section.ClassId == c);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = search.Trim().ToLower();
            e = e.Where(x => (x.Student.FirstName + " " + (x.Student.LastName ?? "")).ToLower().Contains(t) || x.Student.AdmissionNumber.ToLower() == t);
        }
        else if (classId is null) return [];
        var head = await db.FeeCategories.Where(h => h.Code == ModuleFeeLink.TransportCode).Select(h => (Guid?)h.Id).FirstOrDefaultAsync(ct);
        var list = await e.OrderBy(x => x.Section.Class.DisplayOrder).ThenBy(x => x.Section.Name).ThenBy(x => x.RollNumber).Take(80)
            .Select(x => new { x.StudentId, x.Student.FirstName, x.Student.LastName, x.Student.AdmissionNumber, Class = x.Section.Class.Name + " " + x.Section.Name,
                Optional = db.StudentFeeAssignments.Where(a => a.StudentId == x.StudentId && a.AcademicSessionId == session && a.IsActive).Select(a => a.OptionalCategoryIdsJson).FirstOrDefault() })
            .ToListAsync(ct);
        var riders = (await RidersAsync(new RiderQuery(), ct, skipCheck: true)).GroupBy(r => r.StudentId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.FromDate).First());
        return list.Select(x => new TransportCandidate(x.StudentId, string.IsNullOrWhiteSpace(x.LastName) ? x.FirstName : $"{x.FirstName} {x.LastName}", x.Class, x.AdmissionNumber,
            head is { } h && DemandEngine.OptionalIds(x.Optional).Contains(h), riders.GetValueOrDefault(x.StudentId))).ToList();
    }

    public async Task<RiderRow> AssignAsync(AssignTransportRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var s = await settings.GetAsync(ct);
        var session = await db.AcademicSessions.FirstOrDefaultAsync(x => x.IsCurrent, ct) ?? throw new BusinessRuleException("Set a current academic session first.");
        var student = await db.Students.FirstOrDefaultAsync(x => x.Id == req.StudentId, ct) ?? throw new NotFoundException("Student");
        if (student.Status != StudentStatus.Active) throw new BusinessRuleException("This student is no longer at the school.");
        if (!await db.StudentEnrollments.AnyAsync(e => e.StudentId == student.Id && e.IsCurrent && e.AcademicSessionId == session.Id, ct))
            throw new BusinessRuleException("This student isn't in a class this session.");
        var stop = await db.TransportStops.Include(x => x.TransportRoute).ThenInclude(r => r.Vehicle).FirstOrDefaultAsync(x => x.Id == req.StopId, ct) ?? throw new NotFoundException("Stop");
        if (!stop.IsActive || !stop.TransportRoute.IsActive) throw new BusinessRuleException("That stop or route is not in use.");
        if (req.FromDate < session.StartDate || req.FromDate > session.EndDate) throw new BusinessRuleException($"Choose a date within the session ({session.StartDate:dd MMM yyyy} – {session.EndDate:dd MMM yyyy}).");
        if (req.FromDate < student.AdmissionDate) throw new BusinessRuleException("Transport can't start before the admission date.");
        var today = await calendar.TodayAsync(ct);
        if (req.FromDate < today.AddDays(-31)) throw new BusinessRuleException("Back-dating is limited to a month. Ask the fee office to adjust older charges.");

        if (stop.TransportRoute.Vehicle is { } v)
        {
            var load = await PeakLoadAsync(db, v.Id, ct, excludeStudent: student.Id, planned: (stop.TransportRouteId, req.Direction, req.FromDate));
            if (load > v.Capacity) throw new BusinessRuleException($"{v.RegistrationNumber} is full ({v.Capacity} seats). Choose another route or a bigger vehicle.");
        }

        // A change of stop or direction closes the current assignment the day before.
        var existing = await db.StudentTransportMappings.Where(m => m.StudentId == student.Id && m.AcademicSessionId == session.Id && (m.ToDate == null || m.ToDate >= req.FromDate))
            .OrderBy(m => m.FromDate).ToListAsync(ct);
        foreach (var old in existing)
        {
            if (old.TransportStopId == req.StopId && old.Direction == req.Direction && old.FromDate <= req.FromDate && old.ToDate is null)
                throw new BusinessRuleException("The student already uses this stop.");
            if (old.FromDate >= req.FromDate) db.StudentTransportMappings.Remove(old); else old.ToDate = req.FromDate.AddDays(-1);
        }
        await db.SaveChangesAsync(ct);
        var map = new StudentTransportMapping { StudentId = student.Id, TransportStopId = stop.Id, AcademicSessionId = session.Id, Direction = req.Direction, FromDate = req.FromDate,
            Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim() };
        db.StudentTransportMappings.Add(map);
        await db.SaveChangesAsync(ct);
        await SyncFeesAsync(student.Id, session.Id, s, ct);
        await db.SaveChangesAsync(ct);
        var name = string.IsNullOrWhiteSpace(student.LastName) ? student.FirstName : $"{student.FirstName} {student.LastName}";
        var times = req.Direction switch { TransportDirection.Pickup => $"pickup {stop.PickupTime:h\\:mm tt}", TransportDirection.Drop => $"drop {stop.DropTime:h\\:mm tt}", _ => $"pickup {stop.PickupTime:h\\:mm tt}, drop {stop.DropTime:h\\:mm tt}" };
        await notices.AddAsync(await notices.StudentAndParentUsersAsync([student.Id], ct), new Notice("TRANSPORT_ASSIGNED", "School transport",
            $"{name} takes {stop.TransportRoute.Name} from {stop.Name} from {req.FromDate:dd MMM}: {times}.", "विद्यालय परिवहन",
            $"{name} {req.FromDate:dd MMM} से {stop.TransportRoute.Name} पर {stop.Name} से जाएगा/जाएगी।", new { mappingId = map.Id }), NoticeOptions.Default, ct);
        await db.SaveChangesAsync(ct);
        return (await RidersAsync(new RiderQuery { IncludeEnded = true }, ct)).First(r => r.MappingId == map.Id);
    }

    public async Task<RiderRow?> EndAsync(Guid mappingId, EndTransportRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var s = await settings.GetAsync(ct);
        var m = await db.StudentTransportMappings.FirstOrDefaultAsync(x => x.Id == mappingId, ct) ?? throw new NotFoundException("Transport assignment");
        if (m.ToDate is { } t && t < await calendar.TodayAsync(ct)) throw new BusinessRuleException("This assignment has already ended.");
        var removed = req.ToDate < m.FromDate;
        if (removed) db.StudentTransportMappings.Remove(m);
        else { m.ToDate = req.ToDate; if (!string.IsNullOrWhiteSpace(req.Notes)) m.Notes = req.Notes.Trim(); }
        await db.SaveChangesAsync(ct);
        await SyncFeesAsync(m.StudentId, m.AcademicSessionId, s, ct);
        await db.SaveChangesAsync(ct);
        return removed ? null : (await RidersAsync(new RiderQuery { IncludeEnded = true }, ct)).FirstOrDefault(r => r.MappingId == mappingId);
    }

    /// <summary>
    /// Keeps the transport head in step: on while the student has any assignment in the session (dues follow stop and months in
    /// stop mode), off once they have none (only possible while nothing was paid).
    /// </summary>
    private async Task SyncFeesAsync(Guid studentId, Guid sessionId, TransportSettings s, CancellationToken ct)
    {
        var head = await db.FeeCategories.Where(h => h.Code == ModuleFeeLink.TransportCode).Select(h => (Guid?)h.Id).FirstOrDefaultAsync(ct);
        var any = await db.StudentTransportMappings.AnyAsync(m => m.StudentId == studentId && m.AcademicSessionId == sessionId, ct);
        if (head is { } h && s.LinkFees) await fees.SetOptionalHeadAsync(studentId, sessionId, h, any, ct);
        else await fees.RecalculateAsync(studentId, sessionId, ct);
    }

    private async Task RecalculateRidersAsync(IQueryable<StudentTransportMapping> maps, CancellationToken ct)
    {
        foreach (var x in await maps.Select(m => new { m.StudentId, m.AcademicSessionId }).Distinct().ToListAsync(ct))
            await fees.RecalculateAsync(x.StudentId, x.AcademicSessionId, ct);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- reports ----------------

    public async Task<(byte[] Content, string FileName)> RouteSheetPdfAsync(Guid routeId, CancellationToken ct)
    {
        if (!(access.CanManage || await access.OfficeWideAsync(ct))) throw new ForbiddenException();
        var d = await RouteAsync(routeId, ct);
        var today = await calendar.TodayAsync(ct);
        var current = d.Riders.Where(r => r.FromDate <= today && (r.ToDate == null || r.ToDate >= today)).ToList();
        var sheet = new RouteSheet(d.Name, d.Vehicle, d.Driver, d.DriverMobile, d.Attendant, d.AttendantMobile, today,
            d.Stops.Select(s => new RouteSheetStop(s.Sequence, s.Name, s.Landmark, s.PickupTime, s.DropTime, current.Where(r => r.StopId == s.Id)
                .Select(r => new RouteSheetRider(r.Student, r.Class, r.Direction switch { TransportDirection.Pickup => "Pickup", TransportDirection.Drop => "Drop", _ => "Both" }, r.ParentName, r.ParentMobile)).ToList())).ToList(),
            d.Capacity);
        return (pdf.Render(sheet, await header.GetAsync(ct)), $"route-{d.Name.Replace(' ', '-').ToLowerInvariant()}.pdf");
    }

    public async Task<(byte[] Content, string FileName)> RidersExcelAsync(RiderQuery q, CancellationToken ct)
    {
        var rows = await RidersAsync(q, ct);
        return (sheets.Write([new Sheet("Transport", ["Student", "Admission no.", "Class", "Route", "Stop", "Direction", "From", "To", "Monthly fee", "Parent", "Mobile", "Notes"],
            rows.Select(r => (IReadOnlyList<object?>)[r.Student, r.AdmissionNumber, r.Class, r.Route, r.Stop, r.Direction.ToString(), r.FromDate.ToString("yyyy-MM-dd"), r.ToDate?.ToString("yyyy-MM-dd"),
                r.MonthlyFee, r.ParentName, r.ParentMobile, r.Notes]).ToList())]), $"transport-students-{await calendar.TodayAsync(ct):yyyyMMdd}.xlsx");
    }

    public async Task<TransportOverview> OverviewAsync(CancellationToken ct)
    {
        access.EnsureRead();
        var s = await settings.GetAsync(ct);
        var routes = await RoutesAsync(ct);
        var session = await db.AcademicSessions.Where(x => x.IsCurrent).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var head = await db.FeeCategories.Where(h => h.Code == ModuleFeeLink.TransportCode).Select(h => (Guid?)h.Id).FirstOrDefaultAsync(ct);
        int headNoStop = 0, stopNoHead = 0;
        if (head is { } h && session is not null)
        {
            var opted = (await db.StudentFeeAssignments.AsNoTracking().Where(a => a.AcademicSessionId == session && a.IsActive && a.Student.Status == StudentStatus.Active)
                .Select(a => new { a.StudentId, a.OptionalCategoryIdsJson }).ToListAsync(ct)).Where(a => DemandEngine.OptionalIds(a.OptionalCategoryIdsJson).Contains(h)).Select(a => a.StudentId).ToHashSet();
            var riding = (await ActiveOn(db.StudentTransportMappings.AsNoTracking(), today).Where(m => m.AcademicSessionId == session).Select(m => m.StudentId).ToListAsync(ct)).ToHashSet();
            headNoStop = opted.Count(x => !riding.Contains(x));
            stopNoHead = riding.Count(x => !opted.Contains(x));
        }
        var live = await db.Vehicles.CountAsync(v => v.IsActive && v.LastSeenAt != null && v.LastSeenAt > clock.UtcNow.AddMinutes(-5), ct);
        return new TransportOverview(routes.Count(r => r.IsActive), await db.Vehicles.CountAsync(v => v.IsActive, ct), await db.Drivers.CountAsync(d => d.IsActive, ct),
            routes.Sum(r => r.Riders), routes.Where(r => r.IsActive).Sum(r => r.Capacity), routes.Sum(r => r.Stops), live, access.CanManage ? await fleet.AlertsListAsync(ct) : [],
            routes, headNoStop, stopNoHead, s.FeeMode);
    }
}
