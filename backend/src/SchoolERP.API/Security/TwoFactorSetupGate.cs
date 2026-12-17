using Microsoft.AspNetCore.Mvc;

namespace SchoolERP.API.Security;

/// <summary>
/// A user whose school requires two-step verification for their role gets an access token marked "mfa"="setup".
/// Until they finish setup, only sign-in and account-security endpoints answer; everything else is 403
/// with type "two_factor_setup_required" so the apps can send them to the setup screen.
/// </summary>
public sealed class TwoFactorSetupGate(RequestDelegate next)
{
    private static readonly string[] Allowed = ["/api/v1/auth", "/api/v1/account"];

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (ctx.User.Identity?.IsAuthenticated == true && ctx.User.FindFirst("mfa")?.Value == "setup"
            && !Allowed.Any(p => ctx.Request.Path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase)))
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            await ctx.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Type = "two_factor_setup_required",
                Title = "Set up two-step verification to continue. Your school requires it for your role.",
                Status = 403,
                Instance = ctx.Request.Path
            }, options: null, contentType: "application/problem+json");
            return;
        }
        await next(ctx);
    }
}
