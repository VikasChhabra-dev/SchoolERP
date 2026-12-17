using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SchoolERP.Application.Auth;

namespace SchoolERP.API.Controllers;

/// <summary>Sign-in, OTP, token refresh, password reset/activation and sign-out.</summary>
[ApiController]
[Route("api/v1/auth")]
[Produces("application/json")]
public class AuthController(AuthService auth) : ControllerBase
{
    /// <summary>
    /// Sign in with email or mobile number and password. Returns the tokens, or — when the user has two-step
    /// verification on — <c>{ requiresTwoFactor: true, challengeToken, expiresAt }</c> to finish at POST /auth/2fa.
    /// </summary>
    [HttpPost("login"), AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    [ProducesResponseType<AuthResponse>(200), ProducesResponseType<TwoFactorChallenge>(200)]
    public async Task<IActionResult> Login(LoginRequest req, CancellationToken ct) => Result(await auth.LoginAsync(req, ct));

    /// <summary>Second sign-in step: the 6-digit authenticator code (or a recovery code) for the challenge.</summary>
    [HttpPost("2fa"), AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public Task<AuthResponse> TwoFactor(TwoFactorLoginRequest req, CancellationToken ct) => auth.CompleteTwoFactorAsync(req, ct);

    private IActionResult Result(SchoolERP.Application.Auth.SignInResult r) => r.Auth is not null ? Ok(r.Auth) : Ok(r.Challenge);

    /// <summary>Send a one-time code (purpose "login" or "reset"). Always returns 202 to prevent account probing.</summary>
    [HttpPost("otp/request"), AllowAnonymous, EnableRateLimiting(RateLimits.Otp)]
    public async Task<IActionResult> RequestOtp(OtpRequest req, CancellationToken ct)
    {
        await auth.RequestOtpAsync(req, ct);
        return Accepted(new { message = "If the account exists, a code has been sent." });
    }

    /// <summary>Sign in with a one-time code. Like /login, may return a two-step challenge.</summary>
    [HttpPost("otp/login"), AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> OtpLogin(OtpLoginRequest req, CancellationToken ct) => Result(await auth.LoginWithOtpAsync(req, ct));

    /// <summary>Forgot password, or first-time account activation: set a password using a "reset" code.</summary>
    [HttpPost("password/reset"), AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest req, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(req, ct);
        return NoContent();
    }

    /// <summary>Exchange a refresh token for a new access + refresh token pair (rotation).</summary>
    [HttpPost("refresh"), AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public Task<AuthResponse> Refresh(RefreshRequest req, CancellationToken ct) => auth.RefreshAsync(req, ct);

    /// <summary>Sign out this device.</summary>
    [HttpPost("logout"), Authorize]
    public async Task<IActionResult> Logout(LogoutRequest req, CancellationToken ct)
    {
        await auth.LogoutAsync(req, ct);
        return NoContent();
    }

    /// <summary>Sign out of every device.</summary>
    [HttpPost("logout-all"), Authorize]
    public async Task<IActionResult> LogoutAll(CancellationToken ct)
    {
        await auth.LogoutEverywhereAsync(ct);
        return NoContent();
    }

    [HttpPost("password/change"), Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest req, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(req, ct);
        return NoContent();
    }

    /// <summary>Current user's profile, roles and permissions (drives app navigation).</summary>
    [HttpGet("me"), Authorize]
    public Task<UserProfile> Me(CancellationToken ct) => auth.MeAsync(ct);
}

public static class RateLimits
{
    public const string Auth = "auth";
    public const string Otp = "otp";
    public const string Gps = "gps";
    public const string PublicRead = "public-read";
    public const string PublicWrite = "public-write";
}
