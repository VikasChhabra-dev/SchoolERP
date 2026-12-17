using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.Library;
using SchoolERP.Application.Transport;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Jobs;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.API.Controllers;

file static class Mime
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>Library: catalogue (library.read), the desk (library.manage), and each borrower's own loans.</summary>
[ApiController]
[Route("api/v1/library")]
[Authorize(Policies.SchoolMember)]
public class LibraryController(CatalogService catalog, CirculationService desk, LibrarySettingsService settings, LibraryAccess access, IValidator<LibrarySettings> settingsValidator) : ControllerBase
{
    [HttpGet("summary")]
    public Task<LibrarySummary> Summary(CancellationToken ct) => desk.SummaryAsync(ct);

    [HttpGet("settings")]
    public async Task<LibrarySettings> Settings(CancellationToken ct) { access.EnsureRead(); return await settings.GetAsync(ct); }

    [HttpPut("settings")]
    public async Task<LibrarySettings> SaveSettings(LibrarySettings req, CancellationToken ct)
    {
        access.EnsureManage();
        await settingsValidator.ValidateAndThrowAsync(req, ct);
        return await settings.SaveAsync(req, ct);
    }

    // catalogue
    [HttpGet("books")]
    public Task<PagedResult<BookListItem>> Books([FromQuery] string? search, [FromQuery] string? category, [FromQuery] bool available = false, [FromQuery] int page = 1,
        [FromQuery] int pageSize = 30, CancellationToken ct = default) => catalog.ListAsync(search, category, available, page, pageSize, ct);

    [HttpGet("books/facets")]
    public Task<CatalogueFacets> Facets(CancellationToken ct) => catalog.FacetsAsync(ct);

    [HttpGet("books/{id:guid}")]
    public Task<BookDetail> Book(Guid id, CancellationToken ct) => catalog.GetAsync(id, ct);

    [HttpPost("books")]
    public Task<BookDetail> CreateBook(SaveBookRequest req, CancellationToken ct) => catalog.CreateAsync(req, ct);

    [HttpPut("books/{id:guid}")]
    public Task<BookDetail> UpdateBook(Guid id, SaveBookRequest req, CancellationToken ct) => catalog.UpdateAsync(id, req, ct);

    [HttpDelete("books/{id:guid}")]
    public async Task<IActionResult> DeleteBook(Guid id, CancellationToken ct) { await catalog.DeleteAsync(id, ct); return NoContent(); }

    [HttpPost("books/{id:guid}/copies")]
    public Task<BookDetail> AddCopies(Guid id, AddCopiesRequest req, CancellationToken ct) => catalog.AddCopiesAsync(id, req, ct);

    [HttpPut("copies/{id:guid}/status")]
    public Task<BookDetail> CopyStatus(Guid id, CopyStatusRequest req, CancellationToken ct) => catalog.SetCopyStatusAsync(id, req, ct);

    [HttpGet("books/export")]
    public async Task<IActionResult> Export(CancellationToken ct) => File(await catalog.ExportAsync(ct), Mime.Xlsx, "library-catalogue.xlsx");

    [HttpGet("books/template")]
    public IActionResult Template() { access.EnsureManage(); return File(catalog.Template(), Mime.Xlsx, "library-import-template.xlsx"); }

    [HttpPost("books/import"), RequestSizeLimit(10_000_000)]
    public async Task<ImportBooksResult> Import(IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await catalog.ImportAsync(s, ct);
    }

    // desk
    [HttpGet("borrowers")]
    public Task<IReadOnlyList<BorrowerView>> Borrowers([FromQuery] string search, CancellationToken ct) => desk.SearchBorrowersAsync(search, ct);

    [HttpGet("borrowers/student/{id:guid}")]
    public Task<BorrowerView> StudentBorrower(Guid id, CancellationToken ct) => desk.BorrowerViewAsync(id, null, null, ct);

    [HttpGet("borrowers/employee/{type}/{id:guid}")]
    public Task<BorrowerView> EmployeeBorrower(EmployeeType type, Guid id, CancellationToken ct) => desk.BorrowerViewAsync(null, id, type, ct);

    [HttpPost("issue")]
    public Task<LoanView> Issue(IssueRequest req, CancellationToken ct) => desk.IssueAsync(req, ct);

    [HttpGet("return-preview")]
    public Task<ReturnPreview> ReturnPreview([FromQuery] string accession, CancellationToken ct) => desk.PreviewReturnAsync(accession, ct);

    [HttpPost("return")]
    public Task<ReturnResult> Return(ReturnRequest req, CancellationToken ct) => desk.ReturnAsync(req, ct);

    [HttpPost("loans/{id:guid}/renew")]
    public Task<LoanView> Renew(Guid id, CancellationToken ct) => desk.RenewAsync(id, ct);

    [HttpGet("loans")]
    public Task<PagedResult<LoanView>> Loans([FromQuery] LoanQuery q, CancellationToken ct) => desk.LoansAsync(q, ct);

    [HttpGet("loans/export")]
    public async Task<IActionResult> LoansExport([FromQuery] LoanQuery q, CancellationToken ct)
    {
        var (c, n) = await desk.LoansExcelAsync(q, ct);
        return File(c, Mime.Xlsx, n);
    }

    [HttpPost("remind-overdue")]
    public async Task<IActionResult> RemindOverdue(CancellationToken ct) => Ok(new { reminded = await desk.RemindOverdueAsync(ct) });

    [HttpGet("fines")]
    public Task<IReadOnlyList<FineRow>> Fines([FromQuery] bool outstanding = true, CancellationToken ct = default) => desk.FinesAsync(outstanding, ct);

    [HttpPost("fines/{id:guid}/settle")]
    public Task<FineRow> Settle(Guid id, SettleFineRequest req, CancellationToken ct) => desk.SettleFineAsync(id, req, ct);

    [HttpGet("reservations")]
    public Task<IReadOnlyList<ReservationView>> Reservations(CancellationToken ct) => desk.ReservationsAsync(ct);

    [HttpPost("reservations")]
    public Task<ReservationView> Reserve(ReserveRequest req, CancellationToken ct) => desk.ReserveAsync(req, ct);

    [HttpDelete("reservations/{id:guid}")]
    public async Task<IActionResult> CancelReservation(Guid id, CancellationToken ct) { await desk.CancelReservationAsync(id, ct); return NoContent(); }

    /// <summary>The caller's own loans, or a parent's child's (studentId).</summary>
    [HttpGet("me")]
    public Task<MyLibrary> Me([FromQuery] Guid? studentId, CancellationToken ct) => desk.MineAsync(studentId, ct);
}

/// <summary>Transport: fleet, routes and riders (transport.manage), route views (transport.read / office), and each student's own transport.</summary>
[ApiController]
[Route("api/v1/transport")]
[Authorize(Policies.SchoolMember)]
public class TransportController(FleetService fleet, RouteService routes, TransportLiveService live, TransportSettingsService settings, TransportAccess access,
    IValidator<TransportSettings> settingsValidator, GpsSimulator simulator, ICurrentTenant tenant) : ControllerBase
{
    [HttpGet("overview")]
    public Task<TransportOverview> Overview(CancellationToken ct) => routes.OverviewAsync(ct);

    [HttpGet("settings")]
    public async Task<TransportSettings> Settings(CancellationToken ct) { access.EnsureRead(); return await settings.GetAsync(ct); }

    [HttpPut("settings")]
    public async Task<TransportSettings> SaveSettings(TransportSettings req, CancellationToken ct)
    {
        access.EnsureManage();
        await settingsValidator.ValidateAndThrowAsync(req, ct);
        return await settings.SaveAsync(req, ct);
    }

    [HttpGet("alerts")]
    public async Task<IReadOnlyList<AlertRow>> Alerts(CancellationToken ct) { access.EnsureManage(); return await fleet.AlertsListAsync(ct); }

    // vehicles & drivers
    [HttpGet("vehicles")] public Task<IReadOnlyList<VehicleView>> Vehicles(CancellationToken ct) => fleet.VehiclesAsync(ct);
    [HttpPost("vehicles")] public Task<VehicleView> AddVehicle(SaveVehicleRequest req, CancellationToken ct) => fleet.SaveVehicleAsync(null, req, ct);
    [HttpPut("vehicles/{id:guid}")] public Task<VehicleView> SaveVehicle(Guid id, SaveVehicleRequest req, CancellationToken ct) => fleet.SaveVehicleAsync(id, req, ct);
    [HttpDelete("vehicles/{id:guid}")] public async Task<IActionResult> DeleteVehicle(Guid id, CancellationToken ct) { await fleet.DeleteVehicleAsync(id, ct); return NoContent(); }
    [HttpPost("vehicles/{id:guid}/gps-key")] public Task<GpsKeyResult> GpsKey(Guid id, CancellationToken ct) => fleet.NewGpsKeyAsync(id, ct);

    [HttpGet("drivers")] public Task<IReadOnlyList<DriverView>> Drivers(CancellationToken ct) => fleet.DriversAsync(ct);
    [HttpPost("drivers")] public Task<DriverView> AddDriver(SaveDriverRequest req, CancellationToken ct) => fleet.SaveDriverAsync(null, req, ct);
    [HttpPut("drivers/{id:guid}")] public Task<DriverView> SaveDriver(Guid id, SaveDriverRequest req, CancellationToken ct) => fleet.SaveDriverAsync(id, req, ct);
    [HttpDelete("drivers/{id:guid}")] public async Task<IActionResult> DeleteDriver(Guid id, CancellationToken ct) { await fleet.DeleteDriverAsync(id, ct); return NoContent(); }

    // routes & stops
    [HttpGet("routes")] public Task<IReadOnlyList<RouteListItem>> Routes(CancellationToken ct) => routes.RoutesAsync(ct);
    [HttpPost("routes")] public Task<RouteDetail> AddRoute(SaveRouteRequest req, CancellationToken ct) => routes.SaveRouteAsync(null, req, ct);

    [HttpGet("routes/{id:guid}")]
    public async Task<RouteDetail> Route(Guid id, CancellationToken ct) => await routes.RouteAsync(id, ct, await live.RouteLiveAsync(id, ct));

    [HttpPut("routes/{id:guid}")] public Task<RouteDetail> SaveRoute(Guid id, SaveRouteRequest req, CancellationToken ct) => routes.SaveRouteAsync(id, req, ct);
    [HttpDelete("routes/{id:guid}")] public async Task<IActionResult> DeleteRoute(Guid id, CancellationToken ct) { await routes.DeleteRouteAsync(id, ct); return NoContent(); }
    [HttpPost("routes/{id:guid}/stops")] public Task<RouteDetail> AddStop(Guid id, SaveStopRequest req, CancellationToken ct) => routes.SaveStopAsync(id, null, req, ct);
    [HttpPut("routes/{id:guid}/stops/{stopId:guid}")] public Task<RouteDetail> SaveStop(Guid id, Guid stopId, SaveStopRequest req, CancellationToken ct) => routes.SaveStopAsync(id, stopId, req, ct);
    [HttpDelete("routes/{id:guid}/stops/{stopId:guid}")] public Task<RouteDetail> DeleteStop(Guid id, Guid stopId, CancellationToken ct) => routes.DeleteStopAsync(id, stopId, ct);
    [HttpPut("routes/{id:guid}/stops/order")] public Task<RouteDetail> Reorder(Guid id, ReorderStopsRequest req, CancellationToken ct) => routes.ReorderStopsAsync(id, req, ct);
    [HttpGet("routes/{id:guid}/live")] public Task<LiveBus?> Live(Guid id, CancellationToken ct) => live.RouteLiveAsync(id, ct);

    [HttpGet("routes/{id:guid}/sheet")]
    public async Task<IActionResult> Sheet(Guid id, CancellationToken ct)
    {
        var (c, n) = await routes.RouteSheetPdfAsync(id, ct);
        return File(c, "application/pdf", n);
    }

    /// <summary>Development only: drives the route's vehicle along its stops with simulated GPS points.</summary>
    [HttpPost("routes/{id:guid}/simulate")]
    public async Task<IActionResult> Simulate(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        return Ok(new { points = await simulator.StartAsync(tenant.SchoolId ?? throw new ForbiddenException(), id, ct), tickSeconds = simulator.TickSeconds });
    }

    [HttpGet("simulator")]
    public IActionResult SimulatorStatus() => Ok(new { enabled = simulator.Enabled });

    // riders
    [HttpGet("riders")] public Task<IReadOnlyList<RiderRow>> Riders([FromQuery] RiderQuery q, CancellationToken ct) => routes.RidersAsync(q, ct);

    [HttpGet("riders/export")]
    public async Task<IActionResult> RidersExport([FromQuery] RiderQuery q, CancellationToken ct)
    {
        var (c, n) = await routes.RidersExcelAsync(q, ct);
        return File(c, Mime.Xlsx, n);
    }

    [HttpGet("candidates")]
    public Task<IReadOnlyList<TransportCandidate>> Candidates([FromQuery] string? search, [FromQuery] Guid? classId, CancellationToken ct) => routes.CandidatesAsync(search, classId, ct);

    [HttpPost("riders")] public Task<RiderRow> Assign(AssignTransportRequest req, CancellationToken ct) => routes.AssignAsync(req, ct);
    [HttpPost("riders/{id:guid}/end")] public Task<RiderRow?> End(Guid id, EndTransportRequest req, CancellationToken ct) => routes.EndAsync(id, req, ct);

    /// <summary>A student's transport card (their own, or a parent's child's).</summary>
    [HttpGet("me")] public Task<MyTransport> Me([FromQuery] Guid? studentId, CancellationToken ct) => live.ForStudentAsync(studentId, ct);
}

/// <summary>
/// GPS trackers post points here. No login: the device sends its ID and key (headers X-Device-Id, X-Device-Key); the key was
/// shown once when generated and only its hash is stored. Up to 200 points per call.
/// </summary>
[ApiController]
[Route("api/v1/transport/gps")]
[AllowAnonymous]
public class GpsIngestController(SchoolContextRunner runner) : ControllerBase
{
    [HttpPost, EnableRateLimiting(RateLimits.Gps), RequestSizeLimit(200_000)]
    public async Task<IActionResult> Post([FromBody] IReadOnlyList<GpsPing> pings, [FromHeader(Name = "X-Device-Id")] string? deviceId,
        [FromHeader(Name = "X-Device-Key")] string? deviceKey, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(deviceKey)) return Unauthorized();
        var vehicle = await runner.SystemAsync(sp => sp.GetRequiredService<AppDbContext>().Vehicles.IgnoreQueryFilters()
            .Where(v => v.GpsDeviceId == deviceId && !v.IsDeleted && v.IsActive).Select(v => new { v.Id, v.SchoolId, v.GpsKeyHash }).FirstOrDefaultAsync(ct));
        if (vehicle is null || !TransportDocs.KeyMatches(deviceKey, vehicle.GpsKeyHash)) return Unauthorized();
        if (pings.Count is 0 or > 200) return BadRequest(new { title = "Send between 1 and 200 points." });
        var stored = await runner.RunAsync(vehicle.SchoolId, null, sp => sp.GetRequiredService<TransportLiveService>().RecordAsync(vehicle.Id, pings, ct));
        return Ok(new { stored });
    }
}
