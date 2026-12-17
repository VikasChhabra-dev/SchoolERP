using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.Reports;
using SchoolERP.Domain.Authorization;

namespace SchoolERP.API.Controllers;

/// <summary>The report catalogue (reports.read plus each report's module permission), runs, exports and saved reports.</summary>
[ApiController]
[Route("api/v1/reports")]
[Authorize(Policies.SchoolMember)]
public class ReportsController(ReportService reports, SavedReportService saved) : ControllerBase
{
    private ReportArgs Args() => new(Request.Query.ToDictionary(q => q.Key, q => (string?)q.Value.ToString()));

    [HttpGet]
    public Task<ReportCatalog> Catalog(CancellationToken ct) => reports.CatalogAsync(saved, ct);

    [HttpGet("options")]
    public Task<ReportOptions> Options([FromQuery] Guid? sessionId, CancellationToken ct) => reports.OptionsAsync(sessionId, ct);

    [HttpGet("saved")]
    public Task<IReadOnlyList<SavedReportView>> Saved(CancellationToken ct) => saved.ListAsync(ct);

    [HttpPost("saved")]
    public Task<SavedReportView> Save(SaveReportRequest req, CancellationToken ct) => saved.SaveAsync(req, ct);

    [HttpDelete("saved/{id:guid}")]
    public async Task<IActionResult> DeleteSaved(Guid id, CancellationToken ct) { await saved.DeleteAsync(id, ct); return NoContent(); }

    [HttpGet("{key}")]
    public Task<ReportResult> Run(string key, CancellationToken ct) => reports.RunAsync(key, Args(), ct);

    [HttpGet("{key}/excel")]
    public async Task<IActionResult> Excel(string key, CancellationToken ct)
    {
        var (content, name) = await reports.ExcelAsync(key, Args(), ct);
        return File(content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", name);
    }

    [HttpGet("{key}/pdf")]
    public async Task<IActionResult> Pdf(string key, CancellationToken ct)
    {
        var (content, name) = await reports.PdfAsync(key, Args(), ct);
        return File(content, "application/pdf", name);
    }
}

/// <summary>The office dashboard (reports.read or school.manage); each section depends on the caller's module permissions.</summary>
[ApiController]
[Route("api/v1/dashboard")]
[Authorize(Policies.SchoolMember)]
public class DashboardController(DashboardService dashboard, ICurrentUser caller, ICurrentTenant tenant, Infrastructure.IReadModelCache cache) : ControllerBase
{
    /// <summary>Cached for 60 s per school and permission set (the same numbers for everyone with the same access). ?fresh=true skips the cache.</summary>
    [HttpGet]
    public async Task<Dashboard> Get([FromQuery] bool fresh, CancellationToken ct)
    {
        if (!caller.HasPermission(PermissionCatalog.Codes.ReportsRead) && !caller.HasPermission(PermissionCatalog.Codes.SchoolManage)) throw new ForbiddenException();
        if (fresh) return await dashboard.GetAsync(ct);
        var key = $"dashboard:{tenant.SchoolId}:{(caller.IsSuperAdmin ? "sa" : Infrastructure.CacheKeys.Grants(caller.Permissions))}";
        return await cache.GetOrCreateAsync(key, TimeSpan.FromSeconds(60), () => dashboard.GetAsync(ct));
    }
}
