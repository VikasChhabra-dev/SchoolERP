using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.Identity;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

/// <summary>Platform school onboarding (Super Admin).</summary>
[ApiController]
[Route("api/v1/schools")]
[SuperAdminOnly]
public class SchoolsController(SchoolService schools) : ControllerBase
{
    /// <summary>Create a school with its main branch, the 10 built-in roles and a School Admin user.</summary>
    [HttpPost]
    public async Task<ActionResult<CreateSchoolResponse>> Create(CreateSchoolRequest req, CancellationToken ct)
    {
        var res = await schools.CreateAsync(req, ct);
        return Created($"/api/v1/schools/{res.School.Id}", res);
    }

    [HttpGet]
    public Task<PagedResult<SchoolSummary>> List([FromQuery] PageQuery q, CancellationToken ct) => schools.ListAsync(q, ct);

    [HttpPost("{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct) { await schools.SetActiveAsync(id, true, ct); return NoContent(); }

    [HttpPost("{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct) { await schools.SetActiveAsync(id, false, ct); return NoContent(); }
}

/// <summary>Users of the current school.</summary>
[ApiController]
[Route("api/v1/users")]
public class UsersController(UserService users, Application.Auth.TwoFactorService twoFactor) : ControllerBase
{
    /// <summary>Turn off a user's two-step verification (lost phone) and sign them out everywhere.</summary>
    [HttpPost("{id:guid}/2fa/reset"), HasPermission(P.UsersManage)]
    public async Task<IActionResult> ResetTwoFactor(Guid id, CancellationToken ct) { await twoFactor.AdminResetAsync(id, ct); return NoContent(); }

    /// <summary>Sign a user out of every device (their password stays the same).</summary>
    [HttpPost("{id:guid}/sign-out"), HasPermission(P.UsersManage)]
    public async Task<IActionResult> SignOutEverywhere(Guid id, CancellationToken ct) { await users.SignOutEverywhereAsync(id, ct); return NoContent(); }

    [HttpGet, HasPermission(P.UsersRead)]
    public Task<PagedResult<UserListItem>> List([FromQuery] UserListQuery q, CancellationToken ct) => users.ListAsync(q, ct);

    [HttpGet("{id:guid}"), HasPermission(P.UsersRead)]
    public Task<UserDetail> Get(Guid id, CancellationToken ct) => users.GetAsync(id, ct);

    /// <summary>Create a user. Without an initial password the user activates via OTP ("reset" purpose).</summary>
    [HttpPost, HasPermission(P.UsersManage)]
    public async Task<ActionResult<UserDetail>> Create(CreateUserRequest req, CancellationToken ct)
    {
        var u = await users.CreateAsync(req, ct);
        return Created($"/api/v1/users/{u.Id}", u);
    }

    [HttpPut("{id:guid}"), HasPermission(P.UsersManage)]
    public Task<UserDetail> Update(Guid id, UpdateUserRequest req, CancellationToken ct) => users.UpdateAsync(id, req, ct);

    /// <summary>Replace the user's roles. You can only assign roles whose permissions you hold.</summary>
    [HttpPut("{id:guid}/roles"), HasPermission(P.UsersManage)]
    public Task<UserDetail> SetRoles(Guid id, SetUserRolesRequest req, CancellationToken ct) => users.SetRolesAsync(id, req, ct);

    [HttpPost("{id:guid}/activate"), HasPermission(P.UsersManage)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct) { await users.SetActiveAsync(id, true, ct); return NoContent(); }

    /// <summary>Deactivate and sign out everywhere (takes effect within a minute).</summary>
    [HttpPost("{id:guid}/deactivate"), HasPermission(P.UsersManage)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct) { await users.SetActiveAsync(id, false, ct); return NoContent(); }

    [HttpGet("{id:guid}/login-history"), HasPermission(P.AuditRead)]
    public Task<PagedResult<LoginHistoryItem>> LoginHistory(Guid id, [FromQuery] PageQuery q, CancellationToken ct) =>
        users.LoginHistoryAsync(id, q, ct);
}

/// <summary>Configurable roles of the current school.</summary>
[ApiController]
[Route("api/v1/roles")]
public class RolesController(RoleService roles) : ControllerBase
{
    [HttpGet, HasPermission(P.RolesRead)]
    public Task<IReadOnlyList<RoleItem>> List(CancellationToken ct) => roles.ListAsync(ct);

    [HttpGet("{id:guid}"), HasPermission(P.RolesRead)]
    public Task<RoleItem> Get(Guid id, CancellationToken ct) => roles.GetAsync(id, ct);

    [HttpPost, HasPermission(P.RolesManage)]
    public async Task<ActionResult<RoleItem>> Create(CreateRoleRequest req, CancellationToken ct)
    {
        var r = await roles.CreateAsync(req, ct);
        return Created($"/api/v1/roles/{r.Id}", r);
    }

    [HttpPut("{id:guid}"), HasPermission(P.RolesManage)]
    public Task<RoleItem> Update(Guid id, UpdateRoleRequest req, CancellationToken ct) => roles.UpdateAsync(id, req, ct);

    [HttpPut("{id:guid}/permissions"), HasPermission(P.RolesManage)]
    public Task<RoleItem> SetPermissions(Guid id, SetRolePermissionsRequest req, CancellationToken ct) =>
        roles.SetPermissionsAsync(id, req, ct);

    [HttpDelete("{id:guid}"), HasPermission(P.RolesManage)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await roles.DeleteAsync(id, ct); return NoContent(); }
}

/// <summary>The permission catalogue (for the role editor screen).</summary>
[ApiController]
[Route("api/v1/permissions")]
public class PermissionsController(RoleService roles) : ControllerBase
{
    [HttpGet, HasPermission(P.RolesRead)]
    public IReadOnlyList<PermissionItem> List() => roles.Catalog();
}
