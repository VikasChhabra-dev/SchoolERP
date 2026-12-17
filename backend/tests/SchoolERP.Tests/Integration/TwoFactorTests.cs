using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>Phase 16: two-step verification, sessions, school security policy and the audit views.</summary>
public class TwoFactorTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private static async Task<T> Ok<T>(Task<HttpResponseMessage> call)
    {
        var res = await call;
        Assert.True(res.IsSuccessStatusCode, $"{(int)res.StatusCode}: {await res.Content.ReadAsStringAsync()}");
        return (await res.Content.ReadFromJsonAsync<T>(J))!;
    }

    private HttpClient Bearer(string token)
    {
        var c = api.CreateClient();
        c.Timeout = TimeSpan.FromSeconds(20);
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    private Task<HttpResponseMessage> Login(string who, string? device = null) =>
        api.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(Demo, who, ApiFactory.Password, device), J);

    private static string Code(string secret, int offset = 0) =>
        Totp.Code(Totp.Base32Decode(secret), Totp.Step(DateTime.UtcNow) + offset);

    /// <summary>Turns 2FA on for the user; returns the secret and recovery codes.</summary>
    private async Task<(string secret, IReadOnlyList<string> codes)> EnableAsync(HttpClient me)
    {
        var setup = await Ok<TwoFactorSetup>(me.PostAsync("/api/v1/account/2fa/setup", null));
        Assert.StartsWith("otpauth://totp/", setup.OtpAuthUri);
        Assert.StartsWith("<svg", setup.QrSvg.TrimStart());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await me.PostAsJsonAsync("/api/v1/account/2fa/enable", new TwoFactorCodeRequest("000000"), J)).StatusCode);
        var codes = await Ok<RecoveryCodes>(me.PostAsJsonAsync("/api/v1/account/2fa/enable", new TwoFactorCodeRequest(Code(setup.Secret)), J));
        Assert.Equal(10, codes.Codes.Count);
        return (setup.Secret, codes.Codes);
    }

    [Fact]
    public void Totp_matches_the_rfc_6238_test_vectors()
    {
        // RFC 6238 appendix B, SHA-1, secret "12345678901234567890" — the last 6 of the 8-digit values.
        var key = "12345678901234567890"u8.ToArray();
        Assert.Equal("287082", Totp.Code(key, 59 / 30));
        Assert.Equal("081804", Totp.Code(key, 1111111109 / 30));
        Assert.Equal("050471", Totp.Code(key, 1111111111 / 30));
        Assert.Equal("005924", Totp.Code(key, 1234567890 / 30));
        Assert.Equal("279037", Totp.Code(key, 2000000000 / 30));
        Assert.Equal(key, Totp.Base32Decode(Totp.Base32Encode(key)));

        var secret = Totp.Base32Encode(key);
        var now = DateTimeOffset.FromUnixTimeSeconds(1111111109).UtcDateTime;
        Assert.Equal(1111111109 / 30, Totp.Verify(secret, "081804", now, null));
        Assert.Null(Totp.Verify(secret, "081804", now, 1111111109 / 30));          // replay of the same step
        Assert.Null(Totp.Verify(secret, "081804", now.AddMinutes(5), null));       // outside the ±30 s window
        Assert.Null(Totp.Verify(secret, "12345", now, null));
    }

    [Fact]
    public async Task Sign_in_asks_for_the_code_and_accepts_each_code_once()
    {
        var me = await api.ClientForAsync(Demo, "teacher@demo-school.in");
        var (secret, recovery) = await EnableAsync(me);

        var first = await Login("teacher@demo-school.in");
        var challenge = await Ok<TwoFactorChallenge>(Task.FromResult(first));
        Assert.True(challenge.RequiresTwoFactor);
        Assert.False(string.IsNullOrEmpty(challenge.ChallengeToken));

        // The code used to switch 2FA on can't be replayed; the next step's code works.
        var anon = api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/auth/2fa", new TwoFactorLoginRequest(challenge.ChallengeToken, Code(secret)), J)).StatusCode);
        var auth = await Ok<AuthResponse>(anon.PostAsJsonAsync("/api/v1/auth/2fa", new TwoFactorLoginRequest(challenge.ChallengeToken, Code(secret, 1), "Pixel"), J));
        Assert.True(auth.User.TwoFactorEnabled);
        // The challenge is single-use.
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/auth/2fa", new TwoFactorLoginRequest(challenge.ChallengeToken, recovery[0]), J)).StatusCode);

        // Recovery codes work once each.
        var c2 = await Ok<TwoFactorChallenge>(Login("teacher@demo-school.in"));
        await Ok<AuthResponse>(anon.PostAsJsonAsync("/api/v1/auth/2fa", new TwoFactorLoginRequest(c2.ChallengeToken, recovery[0].ToUpperInvariant()), J));
        var c3 = await Ok<TwoFactorChallenge>(Login("teacher@demo-school.in"));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.PostAsJsonAsync("/api/v1/auth/2fa", new TwoFactorLoginRequest(c3.ChallengeToken, recovery[0]), J)).StatusCode);
        var status = await Ok<TwoFactorStatus>(Bearer(auth.AccessToken).GetAsync("/api/v1/account/2fa"));
        Assert.Equal(9, status.RecoveryCodesLeft);

        // OTP sign-in is a first factor too.
        await anon.PostAsJsonAsync("/api/v1/auth/otp/request", new OtpRequest(Demo, "teacher@demo-school.in", OtpPurposes.Login), J);
        var otp = api.Otp.LastCode("teacher@demo-school.in", OtpPurposes.Login)!;
        await Ok<TwoFactorChallenge>(anon.PostAsJsonAsync("/api/v1/auth/otp/login", new OtpLoginRequest(Demo, "teacher@demo-school.in", otp), J));

        // Wrong codes are logged and count toward lockout.
        using var scope = api.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.LoginHistories.AnyAsync(h => h.UserId == auth.User.Id && h.FailureReason == "bad_2fa_code"));

        // Turning it off needs the password and a code.
        var mine = Bearer(auth.AccessToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await mine.PostAsJsonAsync("/api/v1/account/2fa/disable", new DisableTwoFactorRequest("wrong", Code(secret, 1)), J)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await mine.PostAsJsonAsync("/api/v1/account/2fa/disable", new DisableTwoFactorRequest(ApiFactory.Password, recovery[1]), J)).StatusCode);
        await Ok<AuthResponse>(Login("teacher@demo-school.in"));
    }

    [Fact]
    public async Task Repeated_wrong_codes_lock_the_account()
    {
        var me = await api.ClientForAsync(Demo, "library@demo-school.in");
        await EnableAsync(me);
        var anon = api.CreateClient();
        HttpResponseMessage last = null!;
        for (var i = 0; i < 5; i++)
        {
            var c = await Ok<TwoFactorChallenge>(Login("library@demo-school.in"));
            last = await anon.PostAsJsonAsync("/api/v1/auth/2fa", new TwoFactorLoginRequest(c.ChallengeToken, "111111"), J);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, last.StatusCode);
        Assert.Contains("Too many failed attempts", await last.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await Login("library@demo-school.in")).StatusCode);
    }

    [Fact]
    public async Task School_policy_forces_setup_before_anything_else_and_blocks_turning_it_off()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var saved = await Ok<SecuritySettings>(admin.PutAsJsonAsync("/api/v1/security/settings", new SecuritySettings([SystemRole.Cashier], 14), J));
        Assert.Equal([SystemRole.Cashier], saved.TwoFactorRoles);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/v1/security/settings", new SecuritySettings([SystemRole.SuperAdmin], 14), J)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/v1/security/settings", new SecuritySettings([], 90), J)).StatusCode);
        var transport = await api.ClientForAsync(Demo, "transport@demo-school.in");
        try
        {
            var auth = await Ok<AuthResponse>(Login("cashier@demo-school.in"));
            Assert.True(auth.User.TwoFactorSetupRequired);
            var cashier = Bearer(auth.AccessToken);
            var blocked = await cashier.GetAsync("/api/v1/fees/heads");
            Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
            Assert.Contains("two_factor_setup_required", await blocked.Content.ReadAsStringAsync());
            Assert.True((await Ok<TwoFactorStatus>(cashier.GetAsync("/api/v1/account/2fa"))).Required);
            Assert.Equal(HttpStatusCode.OK, (await cashier.GetAsync("/api/v1/auth/me")).StatusCode);

            var (secret, _) = await EnableAsync(cashier);
            var refreshed = await Ok<AuthResponse>(api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(auth.RefreshToken), J));
            Assert.False(refreshed.User.TwoFactorSetupRequired);
            Assert.NotEqual(HttpStatusCode.Forbidden, (await Bearer(refreshed.AccessToken).GetAsync("/api/v1/fees/heads")).StatusCode);

            var disable = await Bearer(refreshed.AccessToken).PostAsJsonAsync("/api/v1/account/2fa/disable", new DisableTwoFactorRequest(ApiFactory.Password, Code(secret, 1)), J);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, disable.StatusCode);

            // Only admins change policy; the overview counts who is covered.
            Assert.Equal(HttpStatusCode.Forbidden, (await Bearer(refreshed.AccessToken).GetAsync("/api/v1/security/settings")).StatusCode);
            var overview = await Ok<Application.Identity.SecurityOverview>(admin.GetAsync("/api/v1/security/overview"));
            Assert.True(overview.UsersWithTwoFactor >= 1);
            Assert.Equal(0, overview.UsersNeedingTwoFactor);

            // Lost phone: the admin resets it and every session of the cashier ends at once.
            var users = await admin.GetFromJsonAsync<PagedResult<Application.Identity.UserListItem>>("/api/v1/users?search=cashier", J);
            var id = users!.Items.Single().Id;
            Assert.True(users.Items.Single().TwoFactorEnabled);
            Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/v1/users/{id}/2fa/reset", null)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(refreshed.AccessToken).GetAsync("/api/v1/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await transport.PostAsync($"/api/v1/users/{id}/2fa/reset", null)).StatusCode);
            Assert.True((await Ok<AuthResponse>(Login("cashier@demo-school.in"))).User.TwoFactorSetupRequired);
        }
        finally
        {
            await admin.PutAsJsonAsync("/api/v1/security/settings", new SecuritySettings([], 30), J);
        }
    }

    [Fact]
    public async Task Devices_can_be_listed_and_signed_out_one_by_one()
    {
        var phone = await Ok<AuthResponse>(Login("parent@demo-school.in", "Android phone"));
        var laptop = await Ok<AuthResponse>(Login("parent@demo-school.in", "Chrome on Windows"));
        var tablet = await Ok<AuthResponse>(Login("parent@demo-school.in", "iPad"));

        var list = await Ok<List<SessionItem>>(Bearer(laptop.AccessToken).GetAsync("/api/v1/account/sessions"));
        Assert.True(list.Count >= 3);
        var current = Assert.Single(list, s => s.Current);
        Assert.Equal("Chrome on Windows", current.Device);

        var phoneSession = list.Single(s => s.Device == "Android phone");
        Assert.Equal(HttpStatusCode.NoContent, (await Bearer(laptop.AccessToken).DeleteAsync($"/api/v1/account/sessions/{phoneSession.Id}")).StatusCode);
        // The phone's access token stops at once and its refresh token is dead.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(phone.AccessToken).GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(phone.RefreshToken), J)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Bearer(tablet.AccessToken).GetAsync("/api/v1/auth/me")).StatusCode);
        // Someone else's session id is just "not found".
        var other = await Ok<AuthResponse>(Login("student@demo-school.in"));
        var otherSession = (await Ok<List<SessionItem>>(Bearer(other.AccessToken).GetAsync("/api/v1/account/sessions"))).First();
        Assert.Equal(HttpStatusCode.NotFound, (await Bearer(laptop.AccessToken).DeleteAsync($"/api/v1/account/sessions/{otherSession.Id}")).StatusCode);

        await Ok<System.Text.Json.JsonElement>(Bearer(laptop.AccessToken).PostAsync("/api/v1/account/sessions/revoke-others", null));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Bearer(tablet.AccessToken).GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Bearer(laptop.AccessToken).GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Single(await Ok<List<SessionItem>>(Bearer(laptop.AccessToken).GetAsync("/api/v1/account/sessions")));
    }

    [Fact]
    public async Task Unused_devices_are_signed_out_after_the_school_inactivity_limit()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        await Ok<SecuritySettings>(admin.PutAsJsonAsync("/api/v1/security/settings", new SecuritySettings([], 7), J));
        try
        {
            var fresh = await Ok<AuthResponse>(Login("accounts@demo-school.in"));
            var idle = await Ok<AuthResponse>(Login("accounts@demo-school.in"));
            using (var scope = api.Services.CreateScope())
            {
                scope.ServiceProvider.GetRequiredService<ExecutionContextOverride>().RunAsSystem();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var hash = scope.ServiceProvider.GetRequiredService<ISecretHasher>().Hash(idle.RefreshToken);
                // Straight to the table: the auditing interceptor (rightly) won't let code rewrite CreatedAt.
                await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE refresh_tokens SET created_at = {DateTime.UtcNow.AddDays(-8)} WHERE token_hash = {hash}");
            }
            var res = await api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(idle.RefreshToken), J);
            Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
            Assert.Contains("inactivity", await res.Content.ReadAsStringAsync());
            await Ok<AuthResponse>(api.CreateClient().PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(fresh.RefreshToken), J));
        }
        finally { await admin.PutAsJsonAsync("/api/v1/security/settings", new SecuritySettings([], 30), J); }
    }

    [Fact]
    public async Task Audit_trail_and_sign_in_history_are_visible_to_auditors_only()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        await Login("transport@demo-school.in");
        await api.CreateClient().PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(Demo, "transport@demo-school.in", "Wrong@2026"), J);

        var failed = await Ok<PagedResult<Application.Identity.SignInItem>>(admin.GetAsync("/api/v1/security/sign-ins?succeeded=false&search=transport"));
        Assert.Contains(failed.Items, i => i.FailureReason == "bad_password" && i.UserName != null);
        var audit = await Ok<PagedResult<Application.Identity.AuditItem>>(admin.GetAsync("/api/v1/security/audit?entityType=User&pageSize=50"));
        Assert.NotEmpty(audit.Items);
        Assert.All(audit.Items, a => Assert.Equal("User", a.EntityType));
        Assert.DoesNotContain(audit.Items, a => a.Changes != null && a.Changes.Contains("passwordHash\":\"") && !a.Changes.Contains("***"));

        var teacher = await api.ClientForAsync(Demo, "transport@demo-school.in");
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/v1/security/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await teacher.GetAsync("/api/v1/security/sign-ins")).StatusCode);
    }
}
