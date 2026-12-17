using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Transport;

/// <summary>Vehicles (documents, GPS tracker) and drivers with attendants.</summary>
public sealed class FleetService(IAppDbContext db, TransportAccess access, TransportSettingsService settings, AttendanceCalendar calendar,
    IValidator<SaveVehicleRequest> vehicleValidator, IValidator<SaveDriverRequest> driverValidator)
{
    private async Task<DocumentAlertBuilder> AlertsAsync(CancellationToken ct) => new(await calendar.TodayAsync(ct), (await settings.GetAsync(ct)).ExpiryWarningDays);

    public static IReadOnlyList<DocumentAlert> VehicleDocs(DocumentAlertBuilder b, Vehicle v) =>
        [b.For("Fitness", v.FitnessValidTill), b.For("Insurance", v.InsuranceValidTill), b.For("Pollution (PUC)", v.PucValidTill), b.For("Permit", v.PermitValidTill)];

    // ---------------- vehicles ----------------

    public async Task<IReadOnlyList<VehicleView>> VehiclesAsync(CancellationToken ct)
    {
        access.EnsureRead();
        var b = await AlertsAsync(ct);
        var vehicles = await db.Vehicles.AsNoTracking().OrderBy(v => v.RegistrationNumber).ToListAsync(ct);
        var routes = await db.TransportRoutes.AsNoTracking().Where(r => r.VehicleId != null).Select(r => new { r.VehicleId, r.Name }).ToListAsync(ct);
        return vehicles.Select(v => View(v, b, routes.Where(r => r.VehicleId == v.Id).Select(r => r.Name).ToList())).ToList();
    }

    private VehicleView View(Vehicle v, DocumentAlertBuilder b, IReadOnlyList<string> routes) =>
        new(v.Id, v.RegistrationNumber, v.VehicleType, v.Model, v.Capacity, v.FitnessValidTill, v.InsuranceValidTill, v.PucValidTill, v.PermitValidTill, VehicleDocs(b, v),
            access.CanManage ? v.GpsDeviceId : null, v.GpsKeyHash != null, v.LastSeenAt, v.LastLatitude, v.LastLongitude, v.LastSpeedKmph, v.IsActive, routes);

    public async Task<VehicleView> SaveVehicleAsync(Guid? id, SaveVehicleRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await vehicleValidator.ValidateAndThrowAsync(req, ct);
        var reg = Normalise(req.RegistrationNumber);
        if (await db.Vehicles.AnyAsync(v => v.RegistrationNumber == reg && v.Id != id, ct)) throw new BusinessRuleException($"Vehicle {reg} is already added.");
        var device = string.IsNullOrWhiteSpace(req.GpsDeviceId) ? null : req.GpsDeviceId.Trim();
        if (device is not null && await db.Vehicles.IgnoreQueryFilters().AnyAsync(v => v.GpsDeviceId == device && v.Id != id, ct))
            throw new BusinessRuleException("That GPS device is already linked to another vehicle.");
        var v = id is null ? new Vehicle() : await db.Vehicles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Vehicle");
        if (id is null) db.Vehicles.Add(v);
        if (!req.IsActive && v.IsActive && await db.TransportRoutes.AnyAsync(r => r.VehicleId == v.Id && r.IsActive, ct))
            throw new BusinessRuleException("This vehicle runs a route. Give the route another vehicle first.");
        if (id is not null && req.Capacity < v.Capacity)
        {
            var load = await RouteService.PeakLoadAsync(db, v.Id, ct);
            if (load > req.Capacity) throw new BusinessRuleException($"{load} students ride this vehicle at once; the capacity can't be less than that.");
        }
        if (v.GpsDeviceId != device) v.GpsKeyHash = null;   // a new device needs a new key
        v.RegistrationNumber = reg; v.VehicleType = req.VehicleType; v.Model = Blank(req.Model); v.Capacity = req.Capacity;
        v.FitnessValidTill = req.FitnessValidTill; v.InsuranceValidTill = req.InsuranceValidTill; v.PucValidTill = req.PucValidTill; v.PermitValidTill = req.PermitValidTill;
        v.GpsDeviceId = device; v.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return (await VehiclesAsync(ct)).First(x => x.Id == v.Id);
    }

    public async Task DeleteVehicleAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var v = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Vehicle");
        if (await db.TransportRoutes.AnyAsync(r => r.VehicleId == id, ct)) throw new BusinessRuleException("A route uses this vehicle. Change the route first.");
        db.Vehicles.Remove(v);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Makes a new key for the vehicle's GPS tracker (shown once; the old key stops working).</summary>
    public async Task<GpsKeyResult> NewGpsKeyAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var v = await db.Vehicles.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Vehicle");
        if (v.GpsDeviceId is null) throw new BusinessRuleException("Enter the tracker's device ID first.");
        var key = TransportDocs.NewKey();
        v.GpsKeyHash = TransportDocs.Hash(key);
        await db.SaveChangesAsync(ct);
        return new GpsKeyResult(v.GpsDeviceId, key, "/api/v1/transport/gps");
    }

    // ---------------- drivers ----------------

    public async Task<IReadOnlyList<DriverView>> DriversAsync(CancellationToken ct)
    {
        access.EnsureRead();
        var b = await AlertsAsync(ct);
        var drivers = await db.Drivers.AsNoTracking().OrderBy(d => d.FullName).ToListAsync(ct);
        var routes = await db.TransportRoutes.AsNoTracking().Where(r => r.DriverId != null).Select(r => new { r.DriverId, r.Name }).ToListAsync(ct);
        return drivers.Select(d => new DriverView(d.Id, d.FullName, d.Mobile, access.CanManage ? d.LicenseNumber : "••••", d.LicenseValidTill, b.For("Driving licence", d.LicenseValidTill),
            d.AttendantName, d.AttendantMobile, d.PoliceVerified, d.IsActive, routes.Where(r => r.DriverId == d.Id).Select(r => r.Name).ToList())).ToList();
    }

    public async Task<DriverView> SaveDriverAsync(Guid? id, SaveDriverRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        await driverValidator.ValidateAndThrowAsync(req, ct);
        var lic = req.LicenseNumber.Trim().ToUpperInvariant();
        if (await db.Drivers.AnyAsync(d => d.LicenseNumber == lic && d.Id != id, ct)) throw new BusinessRuleException("A driver with that licence number is already added.");
        var d = id is null ? new Driver() : await db.Drivers.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Driver");
        if (id is null) db.Drivers.Add(d);
        if (!req.IsActive && d.IsActive && await db.TransportRoutes.AnyAsync(r => r.DriverId == d.Id && r.IsActive, ct))
            throw new BusinessRuleException("This driver drives a route. Give the route another driver first.");
        d.FullName = req.FullName.Trim(); d.Mobile = req.Mobile.Trim(); d.LicenseNumber = lic; d.LicenseValidTill = req.LicenseValidTill;
        d.AttendantName = Blank(req.AttendantName); d.AttendantMobile = Blank(req.AttendantMobile); d.PoliceVerified = req.PoliceVerified; d.IsActive = req.IsActive;
        await db.SaveChangesAsync(ct);
        return (await DriversAsync(ct)).First(x => x.Id == d.Id);
    }

    public async Task DeleteDriverAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var d = await db.Drivers.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Driver");
        if (await db.TransportRoutes.AnyAsync(r => r.DriverId == id, ct)) throw new BusinessRuleException("A route uses this driver. Change the route first.");
        db.Drivers.Remove(d);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Every vehicle and driver document that is missing, expired or expires within the warning period.</summary>
    public async Task<IReadOnlyList<AlertRow>> AlertsListAsync(CancellationToken ct)
    {
        var b = await AlertsAsync(ct);
        var list = new List<AlertRow>();
        foreach (var v in await db.Vehicles.AsNoTracking().Where(v => v.IsActive).ToListAsync(ct))
            list.AddRange(VehicleDocs(b, v).Where(a => a.Level != "ok").Select(a => new AlertRow("vehicle", v.Id, v.RegistrationNumber, a.Document, a.ValidTill, a.DaysLeft, a.Level)));
        foreach (var d in await db.Drivers.AsNoTracking().Where(d => d.IsActive).ToListAsync(ct))
        {
            var a = b.For("Driving licence", d.LicenseValidTill);
            if (a.Level != "ok") list.Add(new AlertRow("driver", d.Id, d.FullName, a.Document, a.ValidTill, a.DaysLeft, a.Level));
            if (!d.PoliceVerified) list.Add(new AlertRow("driver", d.Id, d.FullName, "Police verification", null, null, "missing"));
        }
        return list.OrderBy(a => a.Level switch { "expired" => 0, "missing" => 1, _ => 2 }).ThenBy(a => a.DaysLeft ?? -9999).ToList();
    }

    public static string Normalise(string reg)
    {
        var s = new string(reg.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        // PB65AB1234 → PB 65 AB 1234
        var m = System.Text.RegularExpressions.Regex.Match(s, "^([A-Z]{2})([0-9]{1,2})([A-Z]{0,3})([0-9]{1,4})$");
        return m.Success ? string.Join(' ', new[] { m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value }.Where(x => x.Length > 0)) : s;
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
