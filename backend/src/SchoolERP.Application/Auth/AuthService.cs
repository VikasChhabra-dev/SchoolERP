using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Auth;

public sealed class AuthOptions
{
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 30;
    public int OtpMinutes { get; set; } = 5;
    public int OtpMaxAttempts { get; set; } = 5;
    public int OtpMaxPerWindow { get; set; } = 3;
    public int OtpWindowMinutes { get; set; } = 15;
}

/// <summary>
/// Login, OTP, refresh-token rotation, password reset and logout.
/// Runs before a tenant is known, so it queries with IgnoreQueryFilters() and applies the
/// school scope explicitly. This is the only Application service allowed to do that.
/// </summary>
public sealed class AuthService(
    IAppDbContext db,
    IPasswordHasherService passwords,
    ISecretHasher secrets,
    IAccessTokenService accessTokens,
    IOtpSender otpSender,
    ICurrentUser caller,
    IClock clock,
    AuthOptions options,
    ISessionInvalidator sessions,
    TwoFactorService twoFactor,
    TwoFactorOptions twoFactorOptions,
    SecuritySettingsService securitySettings)
{
    public const string TwoFactorPurpose = "2fa";

    private static string? _dummyHash;
    private string DummyHash => _dummyHash ??= passwords.Hash(Guid.NewGuid().ToString());

    // ---------------- Password login ----------------

    public async Task<SignInResult> LoginAsync(LoginRequest req, CancellationToken ct)
    {
        var (school, user) = await FindUserAsync(req.SchoolCode, req.Identifier, ct);
        var now = clock.UtcNow;

        if (user is null)
        {
            passwords.Verify(DummyHash, req.Password, out _);   // equalise timing: don't reveal which accounts exist
            await RecordLoginAsync(null, req.Identifier, false, "unknown_user", ct);
            throw new UnauthorizedAppException();
        }

        EnsureCanSignIn(user, now);

        if (!passwords.Verify(user.PasswordHash, req.Password, out var needsRehash))
        {
            user.FailedLoginCount++;
            var locked = user.FailedLoginCount >= options.MaxFailedAttempts;
            if (locked)
            {
                user.LockoutEndsAt = now.AddMinutes(options.LockoutMinutes);
                user.FailedLoginCount = 0;
            }
            await RecordLoginAsync(user.Id, req.Identifier, false, locked ? "locked_out" : "bad_password", ct);
            throw new UnauthorizedAppException(locked
                ? $"Too many failed attempts. Try again in {options.LockoutMinutes} minutes."
                : "Invalid credentials.");
        }

        if (needsRehash) user.PasswordHash = passwords.Hash(req.Password);
        return await CompleteSignInAsync(user, school, req.Identifier, req.DeviceInfo, ct);
    }

    // ---------------- OTP ----------------

    /// <summary>Always succeeds from the caller's point of view, so it can't be used to probe accounts.</summary>
    public async Task RequestOtpAsync(OtpRequest req, CancellationToken ct)
    {
        var (_, user) = await FindUserAsync(req.SchoolCode, req.Identifier, ct);
        if (user is null || !user.IsActive) return;

        var destination = Identifiers.LooksLikeEmail(req.Identifier) ? user.Email : user.Mobile;
        if (destination is null) return;

        var now = clock.UtcNow;
        var recent = await db.OtpCodes.CountAsync(o => o.UserId == user.Id && o.Purpose != TwoFactorPurpose
            && o.CreatedAt > now.AddMinutes(-options.OtpWindowMinutes), ct);
        if (recent >= options.OtpMaxPerWindow)
            throw new TooManyRequestsException($"Too many codes requested. Try again in {options.OtpWindowMinutes} minutes.");

        // Only the newest code for a purpose is valid.
        var open = await db.OtpCodes.Where(o => o.UserId == user.Id && o.Purpose == req.Purpose && o.ConsumedAt == null)
            .ToListAsync(ct);
        foreach (var o in open) o.ConsumedAt = now;

        var code = secrets.NewNumericCode(6);
        db.OtpCodes.Add(new OtpCode
        {
            SchoolId = user.SchoolId, UserId = user.Id, Destination = destination, Purpose = req.Purpose,
            CodeHash = secrets.Hash($"{user.Id}:{req.Purpose}:{code}"), ExpiresAt = now.AddMinutes(options.OtpMinutes)
        });
        await db.SaveChangesAsync(ct);
        await otpSender.SendAsync(user.SchoolId, destination, code, req.Purpose, ct);
    }

    public async Task<SignInResult> LoginWithOtpAsync(OtpLoginRequest req, CancellationToken ct)
    {
        var (school, user) = await FindUserAsync(req.SchoolCode, req.Identifier, ct);
        if (user is null) throw new UnauthorizedAppException("Invalid or expired code.");
        EnsureCanSignIn(user, clock.UtcNow);

        await ConsumeOtpAsync(user, OtpPurposes.Login, req.Code, ct);
        MarkDestinationVerified(user, req.Identifier);
        return await CompleteSignInAsync(user, school, req.Identifier, req.DeviceInfo, ct);
    }

    /// <summary>Forgot password and first-time activation: set a new password using an OTP.</summary>
    public async Task ResetPasswordAsync(ResetPasswordRequest req, CancellationToken ct)
    {
        var (_, user) = await FindUserAsync(req.SchoolCode, req.Identifier, ct);
        if (user is null || !user.IsActive) throw new UnauthorizedAppException("Invalid or expired code.");

        await ConsumeOtpAsync(user, OtpPurposes.ResetPassword, req.Code, ct);
        MarkDestinationVerified(user, req.Identifier);
        SetPassword(user, req.NewPassword);
        user.FailedLoginCount = 0;
        user.LockoutEndsAt = null;
        await RevokeAllRefreshTokensAsync(user.Id, ct);
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(user.Id);
    }

    // ---------------- Session ----------------

    public async Task<AuthResponse> RefreshAsync(RefreshRequest req, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var hash = secrets.Hash(req.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
                    ?? throw new UnauthorizedAppException("Session expired. Please sign in again.");

        if (token.RevokedAt is not null)
        {
            // A rotated token was presented again: assume theft and end the whole session family.
            var family = await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null).ToListAsync(ct);
            foreach (var t in family) t.RevokedAt = now;
            await db.SaveChangesAsync(ct);
            sessions.Invalidate(token.UserId);
            throw new UnauthorizedAppException("Session expired. Please sign in again.");
        }
        if (token.ExpiresAt <= now) throw new UnauthorizedAppException("Session expired. Please sign in again.");

        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == token.UserId && !u.IsDeleted, ct)
                   ?? throw new UnauthorizedAppException("Session expired. Please sign in again.");
        EnsureCanSignIn(user, now);

        // Each refresh issues a new token, so the current token's age is the time since this device was last used.
        var policy = await securitySettings.ForSchoolAsync(user.SchoolId, ct);
        if (token.CreatedAt < now.AddDays(-policy.InactiveSignOutDays))
        {
            token.RevokedAt = now;
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedAppException("You were signed out after a period of inactivity. Please sign in again.");
        }

        var school = user.SchoolId is null ? null : await db.Schools.FirstOrDefaultAsync(s => s.Id == user.SchoolId, ct);
        if (user.SchoolId is not null && school is not { IsActive: true })
            throw new UnauthorizedAppException("This school's account is not active.");

        var (raw, next) = NewRefreshToken(user.Id, token.FamilyId, req.DeviceInfo ?? token.DeviceInfo);
        token.RevokedAt = now;
        token.ReplacedByTokenId = next.Id;
        db.RefreshTokens.Add(next);
        var response = await BuildResponseAsync(user, school, raw, next, ct);
        await db.SaveChangesAsync(ct);
        return response;
    }

    public async Task LogoutAsync(LogoutRequest req, CancellationToken ct)
    {
        var hash = secrets.Hash(req.RefreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (token is null || token.UserId != caller.UserId) return;
        var family = await db.RefreshTokens.Where(t => t.FamilyId == token.FamilyId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in family) t.RevokedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(token.UserId);
    }

    public async Task LogoutEverywhereAsync(CancellationToken ct)
    {
        var user = await CurrentUserEntityAsync(ct);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await RevokeAllRefreshTokensAsync(user.Id, ct);
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(user.Id);
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest req, CancellationToken ct)
    {
        var user = await CurrentUserEntityAsync(ct);
        if (!passwords.Verify(user.PasswordHash, req.CurrentPassword, out _))
            throw new UnauthorizedAppException("Current password is incorrect.");
        SetPassword(user, req.NewPassword);
        await RevokeAllRefreshTokensAsync(user.Id, ct);
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(user.Id);
    }

    public async Task<UserProfile> MeAsync(CancellationToken ct)
    {
        var user = await CurrentUserEntityAsync(ct);
        var school = user.SchoolId is null ? null : await db.Schools.FirstOrDefaultAsync(s => s.Id == user.SchoolId, ct);
        var (roles, perms) = await LoadGrantsAsync(user, ct);
        return ToProfile(user, school, roles, perms, !user.TwoFactorEnabled && await twoFactor.IsRequiredAsync(user, ct));
    }

    // ---------------- Helpers ----------------

    private async Task<(School? school, User? user)> FindUserAsync(string? schoolCode, string identifier, CancellationToken ct)
    {
        School? school = null;
        if (!string.IsNullOrWhiteSpace(schoolCode))
        {
            var code = schoolCode.Trim().ToUpperInvariant();
            school = await db.Schools.FirstOrDefaultAsync(s => s.Code == code && s.IsActive, ct);
            if (school is null) return (null, null);
        }

        var schoolId = school?.Id;
        var users = db.Users.IgnoreQueryFilters().Where(u => !u.IsDeleted && u.SchoolId == schoolId);
        if (schoolId is null) users = users.Where(u => u.IsPlatformAdmin);

        User? user;
        if (Identifiers.LooksLikeEmail(identifier))
        {
            var email = Identifiers.NormalizeEmail(identifier);
            user = await users.FirstOrDefaultAsync(u => u.NormalizedEmail == email, ct);
        }
        else
        {
            var mobile = Identifiers.NormalizeMobile(identifier);
            user = mobile is null ? null : await users.FirstOrDefaultAsync(u => u.Mobile == mobile, ct);

            // Students sign in with their admission number.
            if (user is null && schoolId is not null)
            {
                var admission = identifier.Trim().ToUpperInvariant();
                var studentUserId = await db.Students.IgnoreQueryFilters()
                    .Where(s => s.SchoolId == schoolId && !s.IsDeleted && s.AdmissionNumber == admission && s.UserId != null)
                    .Select(s => s.UserId).FirstOrDefaultAsync(ct);
                if (studentUserId is not null) user = await users.FirstOrDefaultAsync(u => u.Id == studentUserId, ct);
            }
        }
        return (school, user);
    }

    private void EnsureCanSignIn(User user, DateTime now)
    {
        if (!user.IsActive) throw new UnauthorizedAppException("This account has been deactivated. Contact the school office.");
        if (user.LockoutEndsAt > now)
            throw new UnauthorizedAppException($"Too many failed attempts. Try again in {options.LockoutMinutes} minutes.");
    }

    private async Task ConsumeOtpAsync(User user, string purpose, string code, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var otp = await db.OtpCodes
            .Where(o => o.UserId == user.Id && o.Purpose == purpose && o.ConsumedAt == null && o.ExpiresAt > now)
            .OrderByDescending(o => o.CreatedAt).FirstOrDefaultAsync(ct);
        if (otp is null) throw new UnauthorizedAppException("Invalid or expired code.");

        otp.Attempts++;
        var expected = Encoding.UTF8.GetBytes(otp.CodeHash);
        var actual = Encoding.UTF8.GetBytes(secrets.Hash($"{user.Id}:{purpose}:{code}"));
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            if (otp.Attempts >= options.OtpMaxAttempts) otp.ConsumedAt = now;
            await db.SaveChangesAsync(ct);
            throw new UnauthorizedAppException("Invalid or expired code.");
        }
        otp.ConsumedAt = now;
    }

    private static void MarkDestinationVerified(User user, string identifier)
    {
        if (Identifiers.LooksLikeEmail(identifier)) user.EmailVerified = true;
        else user.MobileVerified = true;
    }

    private void SetPassword(User user, string newPassword)
    {
        user.PasswordHash = passwords.Hash(newPassword);
        user.MustSetPassword = false;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
    }

    private async Task<SignInResult> CompleteSignInAsync(User user, School? school, string identifier, string? device, CancellationToken ct)
    {
        if (user.TwoFactorEnabled)
        {
            // First factor passed: issue a short-lived, single-use challenge for the authenticator code.
            var now = clock.UtcNow;
            var open = await db.OtpCodes.IgnoreQueryFilters()
                .Where(o => o.UserId == user.Id && o.Purpose == TwoFactorPurpose && o.ConsumedAt == null).ToListAsync(ct);
            foreach (var o in open) o.ConsumedAt = now;
            var token = secrets.NewRandomToken();
            var expires = now.AddMinutes(twoFactorOptions.ChallengeMinutes);
            db.OtpCodes.Add(new OtpCode
            {
                SchoolId = user.SchoolId, UserId = user.Id, Purpose = TwoFactorPurpose,
                Destination = identifier.Length > 200 ? identifier[..200] : identifier,
                CodeHash = secrets.Hash($"{TwoFactorPurpose}:{token}"), ExpiresAt = expires
            });
            await db.SaveChangesAsync(ct);
            return new SignInResult(null, new TwoFactorChallenge(token, expires));
        }
        return new SignInResult(await IssueSessionAsync(user, school, identifier, device, ct), null);
    }

    /// <summary>Second step: the authenticator (or recovery) code for a challenge from password / OTP sign-in.</summary>
    public async Task<AuthResponse> CompleteTwoFactorAsync(TwoFactorLoginRequest req, CancellationToken ct)
    {
        var now = clock.UtcNow;
        var hash = secrets.Hash($"{TwoFactorPurpose}:{req.ChallengeToken}");
        var challenge = await db.OtpCodes.IgnoreQueryFilters()
            .FirstOrDefaultAsync(o => o.CodeHash == hash && o.Purpose == TwoFactorPurpose && o.ConsumedAt == null && o.ExpiresAt > now, ct)
            ?? throw new UnauthorizedAppException("This sign-in has expired. Please start again.");
        var user = await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == challenge.UserId && !u.IsDeleted, ct)
                   ?? throw new UnauthorizedAppException("This sign-in has expired. Please start again.");
        EnsureCanSignIn(user, now);

        challenge.Attempts++;
        if (!twoFactor.CheckCode(user, req.Code))
        {
            if (challenge.Attempts >= twoFactorOptions.ChallengeMaxAttempts) challenge.ConsumedAt = now;
            user.FailedLoginCount++;
            var locked = user.FailedLoginCount >= options.MaxFailedAttempts;
            if (locked) { user.LockoutEndsAt = now.AddMinutes(options.LockoutMinutes); user.FailedLoginCount = 0; challenge.ConsumedAt = now; }
            await RecordLoginAsync(user.Id, challenge.Destination, false, locked ? "locked_out" : "bad_2fa_code", ct);
            throw new UnauthorizedAppException(locked
                ? $"Too many failed attempts. Try again in {options.LockoutMinutes} minutes."
                : "That code didn't match.");
        }
        challenge.ConsumedAt = now;
        return await IssueSessionAsync(user, null, challenge.Destination, req.DeviceInfo, ct);
    }

    private async Task<AuthResponse> IssueSessionAsync(User user, School? school, string identifier, string? device, CancellationToken ct)
    {
        if (user.SchoolId is not null && school is null)
            school = await db.Schools.FirstOrDefaultAsync(s => s.Id == user.SchoolId, ct);

        user.FailedLoginCount = 0;
        user.LockoutEndsAt = null;
        user.LastLoginAt = clock.UtcNow;

        var (raw, refresh) = NewRefreshToken(user.Id, Guid.CreateVersion7(), device);
        db.RefreshTokens.Add(refresh);
        var response = await BuildResponseAsync(user, school, raw, refresh, ct);
        await RecordLoginAsync(user.Id, identifier, true, null, ct);   // saves everything
        sessions.Invalidate(user.Id);                                  // the new session id must be visible at once
        return response;
    }

    private async Task<AuthResponse> BuildResponseAsync(User user, School? school, string rawRefresh, RefreshToken refresh, CancellationToken ct)
    {
        var (roles, perms) = await LoadGrantsAsync(user, ct);
        var setup = !user.TwoFactorEnabled && await twoFactor.IsRequiredAsync(user, ct);
        var access = accessTokens.Create(user, roles, perms, refresh.FamilyId, setup);
        return new AuthResponse(access.Token, access.ExpiresAt, rawRefresh, refresh.ExpiresAt, ToProfile(user, school, roles, perms, setup));
    }

    private async Task<(string[] roles, string[] permissions)> LoadGrantsAsync(User user, CancellationToken ct)
    {
        if (user.IsPlatformAdmin) return (["SuperAdmin"], []);

        var grants = await db.UserRoles.IgnoreQueryFilters()
            .Where(ur => ur.UserId == user.Id && ur.SchoolId == user.SchoolId)
            .Select(ur => new
            {
                ur.Role.Name,
                ur.Role.SystemRole,
                Perms = ur.Role.RolePermissions.Select(rp => rp.Permission.Code)
            })
            .ToListAsync(ct);

        var roles = grants.Select(g => g.SystemRole?.ToString() ?? g.Name).Distinct().ToArray();
        var perms = grants.SelectMany(g => g.Perms).Distinct().OrderBy(p => p).ToArray();
        return (roles, perms);
    }

    private (string raw, RefreshToken entity) NewRefreshToken(Guid userId, Guid familyId, string? device)
    {
        var raw = secrets.NewRandomToken();
        return (raw, new RefreshToken
        {
            UserId = userId, FamilyId = familyId, TokenHash = secrets.Hash(raw),
            ExpiresAt = clock.UtcNow.AddDays(options.RefreshTokenDays),
            DeviceInfo = device?.Length > 200 ? device[..200] : device, IpAddress = caller.IpAddress
        });
    }

    private async Task RevokeAllRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        var active = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in active) t.RevokedAt = clock.UtcNow;
    }

    private async Task RecordLoginAsync(Guid? userId, string identifier, bool ok, string? reason, CancellationToken ct)
    {
        db.LoginHistories.Add(new LoginHistory
        {
            UserId = userId, Identifier = identifier.Length > 200 ? identifier[..200] : identifier,
            Succeeded = ok, FailureReason = reason, IpAddress = caller.IpAddress, UserAgent = caller.UserAgent
        });
        await db.SaveChangesAsync(ct);
    }

    private async Task<User> CurrentUserEntityAsync(CancellationToken ct)
    {
        var id = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
        return await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct)
               ?? throw new UnauthorizedAppException("Not signed in.");
    }

    private static UserProfile ToProfile(User u, School? s, string[] roles, string[] perms, bool twoFactorSetupRequired) =>
        new(u.Id, u.FullName, u.Email, u.Mobile, u.SchoolId, s?.Code, s?.Name, roles, perms,
            u.IsPlatformAdmin, u.MustSetPassword, u.PreferredLanguage, u.TwoFactorEnabled, twoFactorSetupRequired);
}
