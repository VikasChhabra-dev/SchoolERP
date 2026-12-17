using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.API.Controllers;

[ApiController]
[Route("api/v1/system")]
public class SystemController(AppDbContext db) : ControllerBase
{
    /// <summary>Build and schema info, used by deployment smoke tests. Public on purpose; holds no school data.</summary>
    [HttpGet("info"), Microsoft.AspNetCore.Authorization.AllowAnonymous]
    public async Task<IActionResult> Info(CancellationToken ct)
    {
        var applied = await db.Database.GetAppliedMigrationsAsync(ct);
        return Ok(new
        {
            service = "SchoolERP.API",
            version = typeof(Program).Assembly.GetName().Version?.ToString(),
            migrations = applied.Count(),
            serverTimeUtc = DateTime.UtcNow
        });
    }
}
