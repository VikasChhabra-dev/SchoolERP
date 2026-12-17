using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SchoolERP.Application.Auth;
using SchoolERP.Application.Common;
using SchoolERP.Application.Identity;
using SchoolERP.Domain.Enums;
using SchoolERP.Infrastructure.Persistence;

namespace SchoolERP.Tests.Integration;

/// <summary>End-to-end tests of Phase 2 against a real PostgreSQL database.</summary>
public class AuthAndAccessTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Demo = "DEMO";
    private static readonly System.Text.Json.JsonSerializerOptions J = ApiFactory.Json;

    private async Task<HttpResponseMessage> Post(object body, string url, HttpClient? client = null) =>
        await (client ?? api.CreateClient()).PostAsJsonAsync(url, body, J);

    // ---------------- Authentication ----------------

    [Fact]
    public async Task Login_with_email_or_mobile_returns_tokens_roles_and_permissions()
    {
        var byEmail = await api.LoginAsync(Demo, "admin@demo-school.in", ApiFactory.Password);
        Assert.False(string.IsNullOrEmpty(byEmail.AccessToken));
        Assert.Contains("SchoolAdmin", byEmail.User.Roles);
        Assert.Contains("users.manage", byEmail.User.Permissions);
        Assert.Equal("DEMO", byEmail.User.SchoolCode);

        var byMobile = await api.LoginAsync(Demo, "90000 00004", ApiFactory.Password);   // cashier, spaced input
        Assert.Contains("Cashier", byMobile.User.Roles);
        Assert.DoesNotContain("users.manage", byMobile.User.Permissions);

        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", byMobile.AccessToken);
        var me = await client.GetFromJsonAsync<UserProfile>("/api/v1/auth/me", J);
        Assert.Equal("Demo Cashier", me!.FullName);
    }

    [Fact]
    public async Task Wrong_school_code_or_password_is_rejected_without_detail()
    {
        var wrongPwd = await Post(new LoginRequest(Demo, "principal@demo-school.in", "Nope12345"), "/api/v1/auth/login");
        var wrongSchool = await Post(new LoginRequest("NOPE", "principal@demo-school.in", ApiFactory.Password), "/api/v1/auth/login");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPwd.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongSchool.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_five_failed_attempts()
    {
        const string who = "library@demo-school.in";
        for (var i = 0; i < 5; i++)
            await Post(new LoginRequest(Demo, who, "Wrong12345"), "/api/v1/auth/login");

        var correct = await Post(new LoginRequest(Demo, who, ApiFactory.Password), "/api/v1/auth/login");
        Assert.Equal(HttpStatusCode.Unauthorized, correct.StatusCode);
        Assert.Contains("Too many failed attempts", await correct.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Invalid_request_returns_field_errors()
    {
        var res = await Post(new { schoolCode = Demo, identifier = "", password = "" }, "/api/v1/auth/login");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Contains("identifier", body);
        Assert.Contains("password", body);
    }

    [Fact]
    public async Task Refresh_rotates_tokens_and_reuse_kills_the_session_family()
    {
        var first = await api.LoginAsync(Demo, "principal@demo-school.in", ApiFactory.Password);

        var r1 = await Post(new RefreshRequest(first.RefreshToken), "/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var second = (await r1.Content.ReadFromJsonAsync<AuthResponse>(J))!;
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);

        // Replaying the old token = suspected theft → 401 and the newer token dies too.
        var replay = await Post(new RefreshRequest(first.RefreshToken), "/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        var afterReplay = await Post(new RefreshRequest(second.RefreshToken), "/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.Unauthorized, afterReplay.StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token()
    {
        var auth = await api.LoginAsync(Demo, "accounts@demo-school.in", ApiFactory.Password);
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var logout = await Post(new LogoutRequest(auth.RefreshToken), "/api/v1/auth/logout", client);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var refresh = await Post(new RefreshRequest(auth.RefreshToken), "/api/v1/auth/refresh");
        Assert.Equal(HttpStatusCode.Unauthorized, refresh.StatusCode);
    }

    [Fact]
    public async Task Otp_login_works_and_wrong_codes_fail()
    {
        const string mobile = "9000000007";   // student
        var req = await Post(new OtpRequest(Demo, mobile, OtpPurposes.Login), "/api/v1/auth/otp/request");
        Assert.Equal(HttpStatusCode.Accepted, req.StatusCode);
        var code = api.Otp.LastCode("+919000000007", OtpPurposes.Login);
        Assert.NotNull(code);

        var wrong = await Post(new OtpLoginRequest(Demo, mobile, code == "000000" ? "111111" : "000000"), "/api/v1/auth/otp/login");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        var ok = await Post(new OtpLoginRequest(Demo, mobile, code!), "/api/v1/auth/otp/login");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var auth = (await ok.Content.ReadFromJsonAsync<AuthResponse>(J))!;
        Assert.Contains("Student", auth.User.Roles);

        // A code can only be used once.
        var again = await Post(new OtpLoginRequest(Demo, mobile, code!), "/api/v1/auth/otp/login");
        Assert.Equal(HttpStatusCode.Unauthorized, again.StatusCode);
    }

    [Fact]
    public async Task Otp_request_for_unknown_account_looks_identical()
    {
        var res = await Post(new OtpRequest(Demo, "9999999999", OtpPurposes.Login), "/api/v1/auth/otp/request");
        Assert.Equal(HttpStatusCode.Accepted, res.StatusCode);
    }

    [Fact]
    public async Task Password_reset_via_otp_replaces_password_and_ends_old_sessions()
    {
        const string email = "transport@demo-school.in";
        var oldSession = await api.LoginAsync(Demo, email, ApiFactory.Password);

        await Post(new OtpRequest(Demo, email, OtpPurposes.ResetPassword), "/api/v1/auth/otp/request");
        var code = api.Otp.LastCode(email, OtpPurposes.ResetPassword)!;
        var reset = await Post(new ResetPasswordRequest(Demo, email, code, "NewPass@2027"), "/api/v1/auth/password/reset");
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(new LoginRequest(Demo, email, ApiFactory.Password), "/api/v1/auth/login")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await Post(new LoginRequest(Demo, email, "NewPass@2027"), "/api/v1/auth/login")).StatusCode);

        // Old access token and refresh token are both dead.
        var oldClient = api.CreateClient();
        oldClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldSession.AccessToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await oldClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(new RefreshRequest(oldSession.RefreshToken), "/api/v1/auth/refresh")).StatusCode);
    }

    // ---------------- Authorization ----------------

    [Fact]
    public async Task Endpoints_enforce_permissions_per_role()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var cashier = await api.ClientForAsync(Demo, "cashier@demo-school.in");
        var teacher = await api.ClientForAsync(Demo, "teacher@demo-school.in");

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await cashier.GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await Post(new CreateRoleRequest("X", null, []), "/api/v1/roles", teacher)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.CreateClient().GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/v1/schools")).StatusCode);  // platform-only
    }

    [Fact]
    public async Task Admin_can_create_user_who_activates_with_otp()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var roles = await admin.GetFromJsonAsync<List<RoleItem>>("/api/v1/roles", J);
        var teacherRole = roles!.Single(r => r.SystemRole == SystemRole.Teacher);

        var create = await Post(new CreateUserRequest("New Teacher", "new.teacher@demo-school.in", "9811111111",
            [teacherRole.Id], null, "hi"), "/api/v1/users", admin);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var user = (await create.Content.ReadFromJsonAsync<UserDetail>(J))!;
        Assert.True(user.MustSetPassword);
        Assert.Equal("+919811111111", user.Mobile);

        // Duplicate mobile in same school → 409.
        var dup = await Post(new CreateUserRequest("Someone", null, "+91 98111 11111", [teacherRole.Id], null, null), "/api/v1/users", admin);
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        // Activation: OTP → set password → sign in.
        await Post(new OtpRequest(Demo, "9811111111", OtpPurposes.ResetPassword), "/api/v1/auth/otp/request");
        var code = api.Otp.LastCode("+919811111111", OtpPurposes.ResetPassword)!;
        Assert.Equal(HttpStatusCode.NoContent,
            (await Post(new ResetPasswordRequest(Demo, "9811111111", code, "Teach@2026"), "/api/v1/auth/password/reset")).StatusCode);
        var signedIn = await api.LoginAsync(Demo, "9811111111", "Teach@2026");
        Assert.False(signedIn.User.MustSetPassword);
        Assert.Equal("hi", signedIn.User.PreferredLanguage);
    }

    [Fact]
    public async Task Cannot_grant_permissions_you_do_not_hold()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var roles = await admin.GetFromJsonAsync<List<RoleItem>>("/api/v1/roles", J);
        var schoolAdminRole = roles!.Single(r => r.SystemRole == SystemRole.SchoolAdmin);

        // Admin creates a "Front Desk" role that may manage users, and gives it to a new user.
        var fd = await Post(new CreateRoleRequest("Front Desk", "Reception", ["users.read", "users.manage"]), "/api/v1/roles", admin);
        Assert.Equal(HttpStatusCode.Created, fd.StatusCode);
        var frontDesk = (await fd.Content.ReadFromJsonAsync<RoleItem>(J))!;
        var created = await Post(new CreateUserRequest("Reception", "reception@demo-school.in", null, [frontDesk.Id], "Front@2026", null),
            "/api/v1/users", admin);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var reception = await api.ClientForAsync(Demo, "reception@demo-school.in", "Front@2026");
        var users = await reception.GetFromJsonAsync<PagedResult<UserListItem>>("/api/v1/users?search=demo%20teacher", J);
        var teacherId = users!.Items.Single().Id;

        // Reception may manage users but must not be able to hand out School Admin.
        var escalate = await reception.PutAsJsonAsync($"/api/v1/users/{teacherId}/roles", new SetUserRolesRequest([schoolAdminRole.Id]), J);
        Assert.Equal(HttpStatusCode.Forbidden, escalate.StatusCode);

        // The built-in School Admin role can't be edited, built-ins can't be deleted.
        var editAdmin = await admin.PutAsJsonAsync($"/api/v1/roles/{schoolAdminRole.Id}/permissions", new SetRolePermissionsRequest([]), J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, editAdmin.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.DeleteAsync($"/api/v1/roles/{schoolAdminRole.Id}")).StatusCode);
    }

    [Fact]
    public async Task Deactivated_user_is_cut_off_immediately()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var create = await Post(new CreateUserRequest("Temp Staff", "temp@demo-school.in", null,
            [(await admin.GetFromJsonAsync<List<RoleItem>>("/api/v1/roles", J))!.Single(r => r.SystemRole == SystemRole.Librarian).Id],
            "Temp@2026", null), "/api/v1/users", admin);
        var temp = (await create.Content.ReadFromJsonAsync<UserDetail>(J))!;

        var tempClient = await api.ClientForAsync(Demo, "temp@demo-school.in", "Temp@2026");
        Assert.Equal(HttpStatusCode.OK, (await tempClient.GetAsync("/api/v1/auth/me")).StatusCode);   // warms the stamp cache

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostAsync($"/api/v1/users/{temp.Id}/deactivate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await tempClient.GetAsync("/api/v1/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Post(new LoginRequest(Demo, "temp@demo-school.in", "Temp@2026"), "/api/v1/auth/login")).StatusCode);

        // Admins cannot deactivate themselves.
        var me = await admin.GetFromJsonAsync<UserProfile>("/api/v1/auth/me", J);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await admin.PostAsync($"/api/v1/users/{me!.Id}/deactivate", null)).StatusCode);
    }

    // ---------------- Multi-tenancy ----------------

    [Fact]
    public async Task Super_admin_onboards_a_school_whose_data_is_isolated()
    {
        var sa = await api.ClientForAsync(null, ApiFactory.SuperAdminEmail, ApiFactory.SuperAdminPassword);
        var create = await Post(new CreateSchoolRequest("GREENFIELD", "Greenfield Academy", Board.ICSE, "Phase 7", null, "Mohali",
            "Punjab", "160062", "+911720000000", "office@greenfield.in", null,
            "Greenfield Admin", "admin@greenfield.in", null, "Green@2026"), "/api/v1/schools", sa);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var school = (await create.Content.ReadFromJsonAsync<CreateSchoolResponse>(J))!;

        // Same email exists in DEMO? Different school: allowed. Admin of B sees only B's users.
        var bAdmin = await api.ClientForAsync("GREENFIELD", "admin@greenfield.in", "Green@2026");
        var bUsers = await bAdmin.GetFromJsonAsync<PagedResult<UserListItem>>("/api/v1/users?pageSize=200", J);
        Assert.Equal("Greenfield Admin", Assert.Single(bUsers!.Items).FullName);

        var bRoles = await bAdmin.GetFromJsonAsync<List<RoleItem>>("/api/v1/roles", J);
        Assert.Equal(10 - 1, bRoles!.Count);    // 9 school-level built-in roles (Super Admin is platform-only)

        // B admin cannot read or change a DEMO user even with the exact id → 404.
        var demoAdmin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var demoTeacher = (await demoAdmin.GetFromJsonAsync<PagedResult<UserListItem>>("/api/v1/users?search=demo%20teacher", J))!.Items.Single();
        Assert.Equal(HttpStatusCode.NotFound, (await bAdmin.GetAsync($"/api/v1/users/{demoTeacher.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await bAdmin.PostAsync($"/api/v1/users/{demoTeacher.Id}/deactivate", null)).StatusCode);

        // A DEMO role id can't be assigned inside B either.
        var demoRole = (await demoAdmin.GetFromJsonAsync<List<RoleItem>>("/api/v1/roles", J))!.First();
        var cross = await Post(new CreateUserRequest("X", "x@greenfield.in", null, [demoRole.Id], "Xxxx@2026", null), "/api/v1/users", bAdmin);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, cross.StatusCode);

        // Super admin must choose a school to use school endpoints.
        Assert.Equal(HttpStatusCode.Forbidden, (await sa.GetAsync("/api/v1/users")).StatusCode);
        var saInB = await api.ClientForAsync(null, ApiFactory.SuperAdminEmail, ApiFactory.SuperAdminPassword, school.School.Id);
        Assert.Single((await saInB.GetFromJsonAsync<PagedResult<UserListItem>>("/api/v1/users", J))!.Items);
    }

    [Fact]
    public async Task Changes_are_written_to_the_audit_log_with_secrets_masked()
    {
        var admin = await api.ClientForAsync(Demo, "admin@demo-school.in");
        var role = (await admin.GetFromJsonAsync<List<RoleItem>>("/api/v1/roles", J))!.Single(r => r.SystemRole == SystemRole.Parent);
        var created = await Post(new CreateUserRequest("Audit Parent", "audit.parent@demo-school.in", null, [role.Id], "Audit@2026", null),
            "/api/v1/users", admin);
        var user = (await created.Content.ReadFromJsonAsync<UserDetail>(J))!;

        using var scope = api.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var log = await db.AuditLogs.SingleAsync(a => a.EntityType == "User" && a.EntityId == user.Id.ToString() && a.Action == "Added");
        Assert.NotNull(log.UserId);
        using var changes = System.Text.Json.JsonDocument.Parse(log.ChangesJson!);
        Assert.Equal("***", changes.RootElement.GetProperty("PasswordHash").GetString());
        Assert.Equal("audit.parent@demo-school.in", changes.RootElement.GetProperty("Email").GetString());
        Assert.DoesNotContain("AQAAAA", log.ChangesJson);
    }
}
