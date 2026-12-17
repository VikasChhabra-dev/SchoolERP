using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;

namespace SchoolERP.API.Security;

/// <summary>[HasPermission("fees.collect")]: requires the permission claim (Super Admins always pass).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class HasPermissionAttribute(string permission) : AuthorizeAttribute(PolicyPrefix + permission)
{
    public const string PolicyPrefix = "perm:";
}

/// <summary>[SuperAdminOnly]: platform endpoints such as school onboarding.</summary>
public sealed class SuperAdminOnlyAttribute() : AuthorizeAttribute(Policies.SuperAdmin);

public static class Policies
{
    public const string SuperAdmin = "super-admin";
    /// <summary>Signed in and bound to a school (Super Admins must send X-School-Id).</summary>
    public const string SchoolMember = "school-member";
}

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;
public sealed class SchoolContextRequirement : IAuthorizationRequirement;

public sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement req)
    {
        if (context.User.IsInRole("SuperAdmin") || context.User.HasClaim("perm", req.Permission))
            context.Succeed(req);
        return Task.CompletedTask;
    }
}

public sealed class SchoolContextHandler(IHttpContextAccessor accessor) : AuthorizationHandler<SchoolContextRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, SchoolContextRequirement req)
    {
        var hasSchool = context.User.IsInRole("SuperAdmin")
            ? Guid.TryParse(accessor.HttpContext?.Request.Headers[HttpContextIdentity.SchoolHeader].FirstOrDefault(), out _)
            : Guid.TryParse(context.User.FindFirst("school_id")?.Value, out _);
        if (hasSchool) context.Succeed(req);
        return Task.CompletedTask;
    }
}

/// <summary>Builds "perm:xxx" policies on demand; each also requires a school context.</summary>
public sealed class PermissionPolicyProvider(IOptions<AuthorizationOptions> options) : DefaultAuthorizationPolicyProvider(options)
{
    public override async Task<AuthorizationPolicy?> GetPolicyAsync(string policyName)
    {
        if (!policyName.StartsWith(HasPermissionAttribute.PolicyPrefix, StringComparison.Ordinal))
            return await base.GetPolicyAsync(policyName);

        return new AuthorizationPolicyBuilder()
            .RequireAuthenticatedUser()
            .AddRequirements(new SchoolContextRequirement(),
                new PermissionRequirement(policyName[HasPermissionAttribute.PolicyPrefix.Length..]))
            .Build();
    }
}
