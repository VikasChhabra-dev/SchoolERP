using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Transport;

// ---------------- Fleet ----------------

public sealed record SaveVehicleRequest(string RegistrationNumber, string VehicleType, string? Model, int Capacity, DateOnly? FitnessValidTill, DateOnly? InsuranceValidTill,
    DateOnly? PucValidTill, DateOnly? PermitValidTill, string? GpsDeviceId, bool IsActive);

public sealed class SaveVehicleValidator : AbstractValidator<SaveVehicleRequest>
{
    public SaveVehicleValidator()
    {
        RuleFor(x => x.RegistrationNumber).NotEmpty().MaximumLength(20).Matches("^[A-Za-z]{2}[ -]?[0-9]{1,2}[ -]?[A-Za-z]{0,3}[ -]?[0-9]{1,4}$")
            .WithMessage("Enter the registration number like PB 65 AB 1234.");
        RuleFor(x => x.VehicleType).Must(t => t is "Bus" or "Van" or "Car").WithMessage("Choose bus, van or car.");
        RuleFor(x => x.Capacity).InclusiveBetween(1, 120);
        RuleFor(x => x.GpsDeviceId).MaximumLength(64).Matches("^[A-Za-z0-9_.:-]+$").When(x => !string.IsNullOrWhiteSpace(x.GpsDeviceId)).WithMessage("Letters, digits and . _ : - only.");
    }
}

public sealed record DocumentAlert(string Document, DateOnly? ValidTill, int? DaysLeft, string Level);   // ok | soon | expired | missing

public sealed record VehicleView(Guid Id, string RegistrationNumber, string VehicleType, string? Model, int Capacity, DateOnly? FitnessValidTill, DateOnly? InsuranceValidTill,
    DateOnly? PucValidTill, DateOnly? PermitValidTill, IReadOnlyList<DocumentAlert> Documents, string? GpsDeviceId, bool HasGpsKey, DateTime? LastSeenAt,
    decimal? LastLatitude, decimal? LastLongitude, decimal? LastSpeedKmph, bool IsActive, IReadOnlyList<string> Routes);

public sealed record GpsKeyResult(string DeviceId, string Key, string Endpoint);

public sealed record SaveDriverRequest(string FullName, string Mobile, string LicenseNumber, DateOnly LicenseValidTill, string? AttendantName, string? AttendantMobile,
    bool PoliceVerified, bool IsActive);

public sealed class SaveDriverValidator : AbstractValidator<SaveDriverRequest>
{
    public SaveDriverValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Mobile).Matches("^[6-9][0-9]{9}$").WithMessage("Enter a 10-digit mobile number.");
        RuleFor(x => x.AttendantMobile).Matches("^[6-9][0-9]{9}$").When(x => !string.IsNullOrWhiteSpace(x.AttendantMobile)).WithMessage("Enter a 10-digit mobile number.");
        RuleFor(x => x.LicenseNumber).NotEmpty().MaximumLength(30);
        RuleFor(x => x.AttendantName).MaximumLength(120);
    }
}

public sealed record DriverView(Guid Id, string FullName, string Mobile, string LicenseNumber, DateOnly LicenseValidTill, DocumentAlert License, string? AttendantName,
    string? AttendantMobile, bool PoliceVerified, bool IsActive, IReadOnlyList<string> Routes);

// ---------------- Routes & stops ----------------

public sealed record SaveRouteRequest(string Name, string? Code, Guid? VehicleId, Guid? DriverId, bool IsActive);

public sealed class SaveRouteValidator : AbstractValidator<SaveRouteRequest>
{
    public SaveRouteValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Code).MaximumLength(20);
    }
}

public sealed record SaveStopRequest(string Name, string? Landmark, int? Sequence, TimeOnly PickupTime, TimeOnly DropTime, decimal? Latitude, decimal? Longitude, decimal MonthlyFee);

public sealed class SaveStopValidator : AbstractValidator<SaveStopRequest>
{
    public SaveStopValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.Landmark).MaximumLength(200);
        RuleFor(x => x.MonthlyFee).InclusiveBetween(0, 100_000);
        RuleFor(x => x.Latitude).InclusiveBetween(-90, 90).When(x => x.Latitude is not null);
        RuleFor(x => x.Longitude).InclusiveBetween(-180, 180).When(x => x.Longitude is not null);
        RuleFor(x => x).Must(x => (x.Latitude is null) == (x.Longitude is null)).WithMessage("Give both latitude and longitude, or neither.");
    }
}

public sealed record ReorderStopsRequest(IReadOnlyList<Guid> StopIds);

public sealed record RouteListItem(Guid Id, string Name, string? Code, Guid? VehicleId, string? Vehicle, int Capacity, Guid? DriverId, string? Driver, string? DriverMobile,
    int Stops, int Riders, int PeakLoad, decimal? MinFee, decimal? MaxFee, bool IsActive, DateTime? LastSeenAt, int Alerts);

public sealed record StopView(Guid Id, string Name, string? Landmark, int Sequence, TimeOnly PickupTime, TimeOnly DropTime, decimal? Latitude, decimal? Longitude, decimal MonthlyFee, int Riders);

public sealed record RiderRow(Guid MappingId, Guid StudentId, string Student, string? Class, string AdmissionNumber, Guid StopId, string Stop, Guid RouteId, string Route,
    TransportDirection Direction, DateOnly FromDate, DateOnly? ToDate, string? ParentName, string? ParentMobile, decimal MonthlyFee, string? Notes);

public sealed record RouteDetail(Guid Id, string Name, string? Code, Guid? VehicleId, string? Vehicle, int Capacity, Guid? DriverId, string? Driver, string? DriverMobile,
    string? Attendant, string? AttendantMobile, bool IsActive, IReadOnlyList<StopView> Stops, IReadOnlyList<RiderRow> Riders, int PickupLoad, int DropLoad, LiveBus? Live);

// ---------------- Students ----------------

public sealed record AssignTransportRequest(Guid StudentId, Guid StopId, TransportDirection Direction, DateOnly FromDate, string? Notes);
public sealed record EndTransportRequest(DateOnly ToDate, string? Notes);

public sealed record RiderQuery
{
    public Guid? RouteId { get; init; }
    public Guid? StopId { get; init; }
    public Guid? ClassId { get; init; }
    public string? Search { get; init; }
    public bool IncludeEnded { get; init; }
}

public sealed record TransportCandidate(Guid StudentId, string Name, string? Class, string AdmissionNumber, bool HasTransportHead, RiderRow? Current);

// ---------------- Live & overview ----------------

public sealed record GpsPing(decimal Latitude, decimal Longitude, decimal? SpeedKmph, decimal? Heading, DateTime? RecordedAt);

public sealed record LiveBus(Guid VehicleId, string Vehicle, decimal Latitude, decimal Longitude, decimal? SpeedKmph, DateTime LastSeenAt, bool Stale, int? NearestStopIndex,
    string? NearestStop, IReadOnlyList<LivePoint> Trail);

public sealed record LivePoint(decimal Latitude, decimal Longitude, DateTime At);

public sealed record AlertRow(string Kind, Guid Id, string Name, string Document, DateOnly? ValidTill, int? DaysLeft, string Level);

public sealed record TransportOverview(int Routes, int Vehicles, int Drivers, int Riders, int Seats, int Stops, int LiveNow, IReadOnlyList<AlertRow> Alerts,
    IReadOnlyList<RouteListItem> RouteLoads, int TransportHeadWithoutStop, int StopWithoutTransportHead, string FeeMode);

/// <summary>What a student or parent sees: route, stop, times, crew contacts and where the bus is.</summary>
public sealed record MyTransport(Guid StudentId, string Student, bool Uses, string? Route, string? Stop, string? Landmark, TransportDirection? Direction, TimeOnly? PickupTime,
    TimeOnly? DropTime, decimal? MonthlyFee, DateOnly? FromDate, DateOnly? ToDate, string? Vehicle, string? VehicleType, string? Driver, string? DriverMobile,
    string? Attendant, string? AttendantMobile, IReadOnlyList<StopView> Stops, Guid? MyStopId, LiveBus? Live, int? DistanceToStopMeters, int? EtaMinutes);
