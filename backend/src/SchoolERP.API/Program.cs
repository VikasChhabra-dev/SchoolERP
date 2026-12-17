using System.Threading.RateLimiting;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using SchoolERP.API.Controllers;
using SchoolERP.API.Infrastructure;
using SchoolERP.API.Security;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Common;
using SchoolERP.Application.Identity;
using SchoolERP.Infrastructure;
using SchoolERP.Infrastructure.Persistence;
using SchoolERP.Infrastructure.Security;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// ---------- Identity context ----------
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<HttpContextIdentity>();
builder.Services.AddScoped<ICurrentTenant>(sp => sp.GetRequiredService<HttpContextIdentity>());
builder.Services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<HttpContextIdentity>());
builder.Services.AddInfrastructure(config);
builder.Services.AddMemoryCache();
// Session revocation cache: Redis when configured (several API instances), otherwise in-process.
if (config.GetConnectionString("Redis") is { Length: > 0 } redisConnection)
{
    var redisOptions = StackExchange.Redis.ConfigurationOptions.Parse(redisConnection);
    redisOptions.AbortOnConnectFail = false;    // start even if Redis is briefly down; calls fall back to the database
    redisOptions.ConnectTimeout = Math.Min(redisOptions.ConnectTimeout, 2000);
    redisOptions.SyncTimeout = Math.Min(redisOptions.SyncTimeout, 1000);
    redisOptions.AsyncTimeout = Math.Min(redisOptions.AsyncTimeout, 1000);
    builder.Services.AddSingleton<StackExchange.Redis.IConnectionMultiplexer>(_ => StackExchange.Redis.ConnectionMultiplexer.Connect(redisOptions));
    builder.Services.AddSingleton<ISessionStateCache, RedisSessionCache>();
    builder.Services.AddSingleton<IReadModelCache, RedisReadModelCache>();
}
else
{
    builder.Services.AddSingleton<ISessionStateCache, MemorySessionCache>();
    builder.Services.AddSingleton<IReadModelCache, MemoryReadModelCache>();
}
builder.WebHost.ConfigureKestrel(k => k.AddServerHeader = false);
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
    o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
});
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
builder.Services.AddSingleton<ISessionInvalidator>(sp => sp.GetRequiredService<ISessionStateCache>());
builder.Services.AddSingleton<SchoolContextRunner>();

// ---------- Data Protection (encrypts payment gateway secrets) ----------
// Keys are kept outside the database (a mounted volume in Docker, or a KMS-backed key ring in production).
builder.Services.AddDataProtection().SetApplicationName("SchoolERP")
    .PersistKeysToFileSystem(new DirectoryInfo(config["DataProtection:KeysPath"] ?? Path.Combine(builder.Environment.ContentRootPath, "storage", "keys")));

// ---------- Authentication (JWT) ----------
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((o, jwt) =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = jwt.Value.Issuer,
            ValidAudience = jwt.Value.Audience,
            IssuerSigningKey = jwt.Value.Key(),
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = "name",
            RoleClaimType = "role"
        };
        // Revocation: reject tokens whose user was deactivated or whose security stamp rotated
        // (password change, logout-all, role change). Cached for 60 s to keep requests cheap.
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = async ctx =>
            {
                var sub = ctx.Principal?.FindFirst("sub")?.Value;
                var stamp = ctx.Principal?.FindFirst("stamp")?.Value;
                if (!Guid.TryParse(sub, out var userId) || stamp is null) { ctx.Fail("Invalid token."); return; }

                Guid? sid = Guid.TryParse(ctx.Principal?.FindFirst("sid")?.Value, out var s) ? s : null;
                var services = ctx.HttpContext.RequestServices;
                var state = await services.GetRequiredService<ISessionStateCache>().GetAsync(userId, () =>
                    SessionStateLoader.LoadAsync(services.GetRequiredService<AppDbContext>(), userId, services.GetRequiredService<IClock>().UtcNow));
                if (!SessionStateLoader.Accepts(state, stamp, sid)) ctx.Fail("Session revoked.");
            }
        };
    });

// ---------- Authorization ----------
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddScoped<IAuthorizationHandler, SchoolContextHandler>();
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Policies.SuperAdmin, p => p.RequireAuthenticatedUser().RequireRole("SuperAdmin"))
    .AddPolicy(Policies.SchoolMember, p => p.RequireAuthenticatedUser().AddRequirements(new SchoolContextRequirement()));

// ---------- Rate limiting ----------
var authPerMinute = config.GetValue("RateLimiting:AuthPerMinute", 10);
var otpPerMinute = config.GetValue("RateLimiting:OtpPerMinute", 3);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(RateLimits.Auth, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy(RateLimits.Otp, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = otpPerMinute, Window = TimeSpan.FromMinutes(1) }));
    // GPS trackers: per device, generous (a point every few seconds, batched after signal loss).
    o.AddPolicy(RateLimits.Gps, ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Request.Headers["X-Device-Id"].ToString() is { Length: > 0 } d ? $"gps:{d}" : ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimiting:GpsPerMinute", 60), Window = TimeSpan.FromMinutes(1) }));
    // Public admission portal (no login): per visitor IP.
    o.AddPolicy(RateLimits.PublicRead, ctx => RateLimitPartition.GetFixedWindowLimiter(
        $"pr:{ctx.Connection.RemoteIpAddress}",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimiting:PublicReadPerMinute", 60), Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy(RateLimits.PublicWrite, ctx => RateLimitPartition.GetFixedWindowLimiter(
        $"pw:{ctx.Connection.RemoteIpAddress}",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = config.GetValue("RateLimiting:PublicWritePerMinute", 20), Window = TimeSpan.FromMinutes(1) }));
});

// ---------- MVC, validation, errors, docs ----------
builder.Services.AddValidatorsFromAssemblyContaining<LoginRequestValidator>();
builder.Services.AddControllers(o => o.Filters.Add<ValidationFilter>())
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddExceptionHandler<AppExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "SchoolERP API", Version = "v1" });
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
        Description = "Paste the accessToken from /api/v1/auth/login"
    });
    c.AddSecurityRequirement(doc => new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] });
    var xml = Path.Combine(AppContext.BaseDirectory, "SchoolERP.API.xml");
    if (File.Exists(xml)) c.IncludeXmlComments(xml);
    // Two modules may use the same class name (e.g. Configuration and Fees both have CopyStructureRequest):
    // those get their module name in front so every schema id is unique.
    c.CustomSchemaIds(SwaggerSchemaIds.For);
});
// CORS: only for browser clients on other origins (Expo web preview). Native apps and the admin BFF don't need it.
var corsOrigins = config.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(corsOrigins).AllowAnyHeader().WithMethods("GET", "POST", "PUT", "DELETE")));
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>("postgres");

// Client IPs behind the admin-web BFF / reverse proxy. Only listed networks are trusted (loopback by default),
// so a browser can't spoof X-Forwarded-For to dodge rate limits or falsify login history.
builder.Services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
    foreach (var cidr in config.GetSection("ReverseProxy:TrustedNetworks").Get<string[]>() ?? [])
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
});

var app = builder.Build();
ProductionSafetyCheck.Enforce(config, app.Environment, app.Logger);

app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeaders>();
if (!app.Environment.IsDevelopment()) app.UseHsts();
// Compression for data endpoints, never for sign-in answers (tokens next to user-supplied text invite BREACH-style guessing).
app.UseWhen(ctx => !ctx.Request.Path.StartsWithSegments("/api/v1/auth"), b => b.UseResponseCompression());
app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<TwoFactorSetupGate>();
app.UseAuthorization();
app.MapHealthChecks("/health");
app.MapControllers();

// ---------- Startup data ----------
using (var scope = app.Services.CreateScope())
{
    var sp = scope.ServiceProvider;
    if (config.GetValue("Database:MigrateOnStartup", app.Environment.IsDevelopment()))
        using (TenantSessionInterceptor.Suspend())
            await sp.GetRequiredService<AppDbContext>().Database.MigrateAsync();
    // Row-level security: role, grants and a policy on every tenant table (idempotent; covers tables added by migrations).
    await RowLevelSecuritySetup.ApplyAsync(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<RowLevelSecurityOptions>(), CancellationToken.None);
    sp.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
    await sp.GetRequiredService<PermissionSeeder>().SeedAsync(CancellationToken.None);
    await sp.GetRequiredService<DevDataSeeder>().SeedAsync(CancellationToken.None);
}

app.Run();

public partial class Program;


/// <summary>Unique, readable Swagger schema ids.</summary>
internal static class SwaggerSchemaIds
{
    private static readonly HashSet<string> Duplicated = typeof(SchoolERP.Application.Common.PageQuery).Assembly.GetTypes()
        .Concat(typeof(SchoolERP.Domain.Entities.User).Assembly.GetTypes())
        .Concat(typeof(SwaggerSchemaIds).Assembly.GetTypes())
        .Where(t => t.IsPublic || t.IsNestedPublic)
        .GroupBy(t => t.Name).Where(g => g.Select(t => t.FullName).Distinct().Count() > 1)
        .Select(g => g.Key).ToHashSet();

    public static string For(Type t)
    {
        var name = t.IsGenericType ? t.Name[..t.Name.IndexOf('`')] : t.Name;
        if (Duplicated.Contains(t.Name) && t.Namespace is { } ns) name = ns[(ns.LastIndexOf('.') + 1)..] + name;
        return t.IsGenericType ? name + "Of" + string.Join("And", t.GetGenericArguments().Select(For)) : name;
    }
}
