using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Common;

namespace SchoolERP.Tests.Integration;

/// <summary>
/// Boots the real API against a throw-away PostgreSQL database (created and dropped per test class).
/// Uses the Development seeder, so the DEMO school and its role users exist.
/// Connection: env TEST_POSTGRES (defaults to localhost postgres/postgres).
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Demo@2026";
    public const string SuperAdminEmail = "superadmin@schoolerp.local";
    public const string SuperAdminPassword = "SuperAdmin@2026";

    private readonly string _dbName = "school_erp_test_" + Guid.NewGuid().ToString("N")[..10];
    private static string BaseConnection =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES") ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres";

    public CapturingOtpSender Otp { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.UseSetting("ConnectionStrings:Postgres", $"{BaseConnection};Database={_dbName}");
        builder.UseSetting("RateLimiting:AuthPerMinute", "1000");
        builder.UseSetting("RateLimiting:OtpPerMinute", "1000");
        builder.UseSetting("RateLimiting:PublicWritePerMinute", "1000");
        builder.UseSetting("RateLimiting:PublicReadPerMinute", "1000");
        builder.UseSetting("Seed:SuperAdminEmail", SuperAdminEmail);
        builder.UseSetting("Seed:SuperAdminPassword", SuperAdminPassword);
        builder.UseSetting("Seed:DemoPassword", Password);
        builder.UseSetting("Jobs:Enabled", "false");
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IOtpSender>();
            s.AddSingleton<IOtpSender>(Otp);
        });
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(BaseConnection + ";Database=postgres");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS {_dbName} WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<AuthResponse> LoginAsync(string? school, string identifier, string password)
    {
        var res = await CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(school, identifier, password));
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<AuthResponse>(Json))!;
    }

    public async Task<HttpClient> ClientForAsync(string? school, string identifier, string? password = null, Guid? actAsSchool = null)
    {
        var auth = await LoginAsync(school, identifier, password ?? Password);
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        if (actAsSchool is not null) client.DefaultRequestHeaders.Add("X-School-Id", actAsSchool.ToString());
        return client;
    }
}

public sealed class CapturingOtpSender : IOtpSender
{
    private readonly ConcurrentDictionary<string, string> _last = new();
    public Task SendAsync(Guid? schoolId, string destination, string code, string purpose, CancellationToken ct)
    {
        _last[$"{destination}|{purpose}"] = code;
        return Task.CompletedTask;
    }
    public string? LastCode(string destination, string purpose) => _last.TryGetValue($"{destination}|{purpose}", out var c) ? c : null;
}
