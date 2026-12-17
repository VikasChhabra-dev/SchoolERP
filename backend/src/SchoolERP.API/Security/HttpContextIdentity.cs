using System.Security.Claims;
using SchoolERP.Application.Common;

namespace SchoolERP.API.Security;

/// <summary>
/// Tenant and user come only from the validated JWT ("sub", "school_id", roles, "perm").
/// A Super Admin may act inside one school by sending X-School-Id; for everyone else the header is ignored.
/// Outside a request (seeding, jobs) the explicit ExecutionContextOverride applies.
/// </summary>
public sealed class HttpContextIdentity(IHttpContextAccessor accessor, ExecutionContextOverride system) : ICurrentTenant, ICurrentUser
{
    public const string SchoolHeader = "X-School-Id";
    private HttpContext? Http => accessor.HttpContext;
    private ClaimsPrincipal? Principal => Http?.User;

    public bool IsAuthenticated => system.IsSystem || Principal?.Identity?.IsAuthenticated == true;
    public bool IsSuperAdmin => system.IsSystem || (Principal?.Identity?.IsAuthenticated == true && Principal.IsInRole("SuperAdmin"));

    public Guid? UserId => system.IsSystem ? system.ActingUserId :
        Guid.TryParse(Principal?.FindFirstValue("sub") ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

    public Guid? SchoolId
    {
        get
        {
            if (system.IsSystem) return system.SchoolId;
            if (Principal?.Identity?.IsAuthenticated != true) return null;
            if (IsSuperAdmin)
                return Guid.TryParse(Http?.Request.Headers[SchoolHeader].FirstOrDefault(), out var overrideId) ? overrideId : null;
            return Guid.TryParse(Principal.FindFirstValue("school_id"), out var id) ? id : null;
        }
    }

    public Guid? BranchId => Guid.TryParse(Principal?.FindFirstValue("branch_id"), out var id) ? id : null;

    public IReadOnlyCollection<string> Roles =>
        Principal?.FindAll("role").Select(c => c.Value).ToArray() ?? [];

    public IReadOnlyCollection<string> Permissions =>
        Principal?.FindAll("perm").Select(c => c.Value).ToHashSet() ?? [];

    public string? IpAddress => Http?.Connection.RemoteIpAddress?.ToString();
    public Guid? SessionId => !system.IsSystem && Guid.TryParse(Principal?.FindFirstValue("sid"), out var sid) ? sid : null;
    public string? UserAgent => Http?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua[..Math.Min(ua.Length, 300)] : null;
}
