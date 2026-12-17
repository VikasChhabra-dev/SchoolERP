using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SchoolERP.Application.Common;

namespace SchoolERP.API.Infrastructure;

/// <summary>Runs the FluentValidation validator for every action argument that has one → 400 with field errors.</summary>
public sealed class ValidationFilter(IServiceProvider services) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        foreach (var arg in context.ActionArguments.Values)
        {
            if (arg is null) continue;
            var validatorType = typeof(IValidator<>).MakeGenericType(arg.GetType());
            if (services.GetService(validatorType) is not IValidator validator) continue;

            var result = await validator.ValidateAsync(new ValidationContext<object>(arg), context.HttpContext.RequestAborted);
            if (!result.IsValid)
            {
                var errors = result.Errors
                    .GroupBy(e => string.IsNullOrEmpty(e.PropertyName) ? "request" : JsonName(e.PropertyName))
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray());
                context.Result = new BadRequestObjectResult(new ValidationProblemDetails(errors)
                {
                    Title = "Please correct the highlighted fields.", Status = StatusCodes.Status400BadRequest
                });
                return;
            }
        }
        await next();
    }

    private static string JsonName(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}

/// <summary>Maps application exceptions to RFC 7807 responses. Unknown errors never leak details.</summary>
public sealed class AppExceptionHandler(ILogger<AppExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        var (status, title) = ex switch
        {
            ValidationException v => (400, v.Errors.FirstOrDefault()?.ErrorMessage ?? "Invalid request."),
            UnauthorizedAppException => (401, ex.Message),
            ForbiddenException => (403, ex.Message),
            NotFoundException => (404, ex.Message),
            ConflictException => (409, ex.Message),
            DbUpdateConcurrencyException => (409, "The record was changed by someone else. Reload and try again."),
            DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
                (409, "A record with the same unique value already exists."),
            BusinessRuleException => (422, ex.Message),
            DomainRuleViolationException => (422, ex.Message),
            TooManyRequestsException => (429, ex.Message),
            _ => (500, "An unexpected error occurred.")
        };

        if (status == 500) logger.LogError(ex, "Unhandled exception for {Path}", ctx.Request.Path);
        else if (ex is DomainRuleViolationException) logger.LogWarning("Domain rule violation: {Message}", ex.Message);

        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status, Title = title, Instance = ctx.Request.Path,
            Extensions = { ["traceId"] = ctx.TraceIdentifier }
        }, ct);
        return true;
    }
}
