using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Identity;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

/// <summary>The signed-in user's own security: two-step verification and signed-in devices. Works for every role.</summary>
[ApiController]
[Route("api/v1/account")]
[Authorize]
public class AccountController(TwoFactorService twoFactor, AccountSessionService sessions) : ControllerBase
{
    [HttpGet("2fa")]
    public Task<TwoFactorStatus> Status(CancellationToken ct) => twoFactor.StatusAsync(ct);

    /// <summary>Start setup: a new secret with its otpauth:// link and QR code (SVG). Nothing changes until /2fa/enable.</summary>
    [HttpPost("2fa/setup")]
    public Task<TwoFactorSetup> Setup(CancellationToken ct) => twoFactor.BeginSetupAsync(ct);

    /// <summary>Confirm with a code from the app. Returns 10 one-time recovery codes, shown only this once.</summary>
    [HttpPost("2fa/enable")]
    public Task<RecoveryCodes> Enable(TwoFactorCodeRequest req, CancellationToken ct) => twoFactor.EnableAsync(req, ct);

    [HttpPost("2fa/disable")]
    public async Task<IActionResult> Disable(DisableTwoFactorRequest req, CancellationToken ct) { await twoFactor.DisableAsync(req, ct); return NoContent(); }

    /// <summary>Replace the recovery codes (old ones stop working). Needs a current authenticator code.</summary>
    [HttpPost("2fa/recovery-codes")]
    public Task<RecoveryCodes> RecoveryCodes(TwoFactorCodeRequest req, CancellationToken ct) => twoFactor.RegenerateRecoveryCodesAsync(req, ct);

    /// <summary>Devices signed in to this account.</summary>
    [HttpGet("sessions")]
    public Task<IReadOnlyList<SessionItem>> Sessions(CancellationToken ct) => sessions.ListAsync(ct);

    [HttpDelete("sessions/{id:guid}")]
    public async Task<IActionResult> Revoke(Guid id, CancellationToken ct) { await sessions.RevokeAsync(id, ct); return NoContent(); }

    /// <summary>Sign out every other device, keeping this one.</summary>
    [HttpPost("sessions/revoke-others")]
    public async Task<object> RevokeOthers(CancellationToken ct) => new { revoked = await sessions.RevokeOthersAsync(ct) };
}

/// <summary>School security: policy, audit trail and sign-in activity.</summary>
[ApiController]
[Route("api/v1/security")]
[Authorize(Policies.SchoolMember)]
public class SecurityController(SecuritySettingsService settings, SecurityAuditService audit) : ControllerBase
{
    [HttpGet("settings"), HasPermission(P.AuditRead)]
    public Task<SecuritySettings> GetSettings(CancellationToken ct) => settings.GetAsync(ct);

    /// <summary>Which roles must use two-step verification, and the inactivity sign-out. Applies at each user's next token refresh.</summary>
    [HttpPut("settings"), HasPermission(P.SchoolManage), HasPermission(P.UsersManage)]
    public Task<SecuritySettings> SaveSettings(SecuritySettings req, CancellationToken ct) => settings.SaveAsync(req, ct);

    [HttpGet("overview"), HasPermission(P.AuditRead)]
    public async Task<SecurityOverview> Overview(CancellationToken ct) => await audit.OverviewAsync(await settings.GetAsync(ct), ct);

    [HttpGet("audit"), HasPermission(P.AuditRead)]
    public Task<Application.Common.PagedResult<AuditItem>> Audit([FromQuery] AuditQuery q, CancellationToken ct) => audit.AuditAsync(q, ct);

    [HttpGet("sign-ins"), HasPermission(P.AuditRead)]
    public Task<Application.Common.PagedResult<SignInItem>> SignIns([FromQuery] SignInQuery q, CancellationToken ct) => audit.SignInsAsync(q, ct);
}
