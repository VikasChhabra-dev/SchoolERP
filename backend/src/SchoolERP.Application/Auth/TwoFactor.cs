using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Auth;

// ============================================================ contracts

/// <summary>Returned by password / OTP sign-in. Either the tokens, or a second-step challenge.</summary>
public sealed record SignInResult(AuthResponse? Auth, TwoFactorChallenge? Challenge);

public sealed record TwoFactorChallenge(string ChallengeToken, DateTime ExpiresAt)
{
    public bool RequiresTwoFactor => true;
}

/// <param name="Code">6-digit code from the authenticator app, or a recovery code (xxxxx-xxxxx).</param>
public sealed record TwoFactorLoginRequest(string ChallengeToken, string Code, string? DeviceInfo = null);

public sealed record TwoFactorStatus(bool Enabled, DateTime? EnabledAt, int RecoveryCodesLeft, bool Required, bool SetupInProgress);
public sealed record TwoFactorSetup(string Secret, string OtpAuthUri, string QrSvg);
public sealed record TwoFactorCodeRequest(string Code);
public sealed record DisableTwoFactorRequest(string Password, string Code);
public sealed record RecoveryCodes(IReadOnlyList<string> Codes);

public sealed record SessionItem(Guid Id, string? Device, string? IpAddress, DateTime StartedAt, DateTime LastActiveAt, DateTime ExpiresAt, bool Current);

/// <param name="TwoFactorRoles">System roles that must use two-step verification (e.g. SchoolAdmin, Principal, Accountant).</param>
/// <param name="InactiveSignOutDays">Sign a device out after this many days without use (1–30). Refresh tokens live 30 days at most.</param>
public sealed record SecuritySettings(IReadOnlyList<SystemRole> TwoFactorRoles, int InactiveSignOutDays)
{
    public static readonly SecuritySettings Default = new([], 30);
}

public sealed class SecuritySettingsValidator : AbstractValidator<SecuritySettings>
{
    public SecuritySettingsValidator()
    {
        RuleFor(x => x.TwoFactorRoles).NotNull();
        RuleForEach(x => x.TwoFactorRoles).IsInEnum().NotEqual(SystemRole.SuperAdmin).WithMessage("Super Admin is a platform role.");
        RuleFor(x => x.InactiveSignOutDays).InclusiveBetween(1, 30);
    }
}

public sealed class TwoFactorLoginValidator : AbstractValidator<TwoFactorLoginRequest>
{
    public TwoFactorLoginValidator()
    {
        RuleFor(x => x.ChallengeToken).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
        RuleFor(x => x.DeviceInfo).MaximumLength(500);
    }
}

public sealed class TwoFactorCodeValidator : AbstractValidator<TwoFactorCodeRequest>
{
    public TwoFactorCodeValidator() => RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
}

public sealed class DisableTwoFactorValidator : AbstractValidator<DisableTwoFactorRequest>
{
    public DisableTwoFactorValidator()
    {
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
    }
}

// ============================================================ TOTP (RFC 6238 / RFC 4226)

public static class Totp
{
    public const int Digits = 6;
    public const int PeriodSeconds = 30;
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string NewSecret() => Base32Encode(RandomNumberGenerator.GetBytes(20));   // 160-bit, as RFC 4226 recommends

    public static long Step(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds() / PeriodSeconds;

    public static string Code(byte[] key, long step)
    {
        Span<byte> counter = stackalloc byte[8];
        for (var i = 7; i >= 0; i--) { counter[i] = (byte)(step & 0xff); step >>= 8; }
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    /// <summary>Accepts the current step and one either side (clock drift). Returns the matched step, never one at or before lastStep.</summary>
    public static long? Verify(string base32Secret, string code, DateTime utcNow, long? lastStep)
    {
        code = new string(code.Where(char.IsDigit).ToArray());
        if (code.Length != Digits) return null;
        var key = Base32Decode(base32Secret);
        var now = Step(utcNow);
        long? match = null;
        for (var s = now - 1; s <= now + 1; s++)
        {
            // Compare every candidate in constant time; don't stop early.
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, s)), Encoding.ASCII.GetBytes(code)) && s > (lastStep ?? long.MinValue))
                match ??= s;
        }
        return match;
    }

    public static string Uri(string issuer, string account, string secret)
    {
        var label = System.Uri.EscapeDataString($"{issuer}:{account}");
        return $"otpauth://totp/{label}?secret={secret}&issuer={System.Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={PeriodSeconds}";
    }

    public static string Base32Encode(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b; bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]); bits -= 5; }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Base32Decode(string text)
    {
        text = text.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var bytes = new List<byte>(text.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in text)
        {
            var v = Alphabet.IndexOf(c);
            if (v < 0) throw new FormatException("Invalid base32 secret.");
            buffer = (buffer << 5) | v; bits += 5;
            if (bits >= 8) { bytes.Add((byte)(buffer >> (bits - 8))); bits -= 8; }
        }
        return bytes.ToArray();
    }
}

// ============================================================ settings

public sealed class SecuritySettingsService(IAppDbContext db)
{
    public const string Key = "security";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public async Task<SecuritySettings> GetAsync(CancellationToken ct)
    {
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        return Parse(row?.Value);
    }

    /// <summary>For sign-in, which runs before a tenant is set.</summary>
    public async Task<SecuritySettings> ForSchoolAsync(Guid? schoolId, CancellationToken ct)
    {
        if (schoolId is null) return SecuritySettings.Default;
        var row = await db.SchoolSettings.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.SchoolId == schoolId && x.Key == Key, ct);
        return Parse(row?.Value);
    }

    public async Task<SecuritySettings> SaveAsync(SecuritySettings s, CancellationToken ct)
    {
        s = s with { TwoFactorRoles = s.TwoFactorRoles.Distinct().OrderBy(r => r).ToList() };
        var json = JsonSerializer.Serialize(s, Json);
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json });
        else row.Value = json;
        await db.SaveChangesAsync(ct);
        return s;
    }

    private static SecuritySettings Parse(string? json)
    {
        if (json is null) return SecuritySettings.Default;
        try { return JsonSerializer.Deserialize<SecuritySettings>(json, Json) ?? SecuritySettings.Default; }
        catch (JsonException) { return SecuritySettings.Default; }
    }

    /// <summary>True when any of the user's system roles is on the school's two-step list.</summary>
    public static bool Requires(SecuritySettings s, IEnumerable<string> roles) =>
        roles.Any(r => Enum.TryParse<SystemRole>(r, out var sr) && s.TwoFactorRoles.Contains(sr));
}

// ============================================================ the user's own 2FA

public sealed class TwoFactorOptions
{
    public string Issuer { get; set; } = "School ERP";
    public int ChallengeMinutes { get; set; } = 5;
    public int ChallengeMaxAttempts { get; set; } = 5;
    /// <summary>Platform super admins must use two-step verification (recommended for production).</summary>
    public bool RequireForSuperAdmin { get; set; }
}

public sealed class TwoFactorService(
    IAppDbContext db,
    ITwoFactorSecretProtector protector,
    ISecretHasher secrets,
    IPasswordHasherService passwords,
    ICurrentUser caller,
    IClock clock,
    IQrCodeRenderer qr,
    TwoFactorOptions options,
    SecuritySettingsService settings,
    ISessionInvalidator sessions)
{
    public const int RecoveryCodeCount = 10;

    public async Task<TwoFactorStatus> StatusAsync(CancellationToken ct)
    {
        var user = await MeAsync(ct);
        return new TwoFactorStatus(user.TwoFactorEnabled, user.TwoFactorEnabledAt, user.TwoFactorRecoveryHashes.Count,
            await IsRequiredAsync(user, ct), user.TwoFactorPendingSecret is not null);
    }

    public async Task<TwoFactorSetup> BeginSetupAsync(CancellationToken ct)
    {
        var user = await MeAsync(ct);
        if (user.TwoFactorEnabled) throw new BusinessRuleException("Two-step verification is already on. Turn it off first to move to a new device.");
        var secret = Totp.NewSecret();
        user.TwoFactorPendingSecret = protector.Protect(secret);
        await db.SaveChangesAsync(ct);

        var school = user.SchoolId is null ? null : await db.Schools.IgnoreQueryFilters().Where(s => s.Id == user.SchoolId).Select(s => s.Name).FirstOrDefaultAsync(ct);
        var account = user.Email ?? user.Mobile ?? user.FullName;
        var uri = Totp.Uri(school is null ? options.Issuer : $"{options.Issuer} ({school})", account, secret);
        return new TwoFactorSetup(string.Join(' ', secret.Chunk(4).Select(c => new string(c))), uri, qr.Svg(uri));
    }

    public async Task<RecoveryCodes> EnableAsync(TwoFactorCodeRequest req, CancellationToken ct)
    {
        var user = await MeAsync(ct);
        if (user.TwoFactorEnabled) throw new BusinessRuleException("Two-step verification is already on.");
        if (user.TwoFactorPendingSecret is null) throw new BusinessRuleException("Start the setup first.");
        var secret = protector.Unprotect(user.TwoFactorPendingSecret);
        var step = Totp.Verify(secret, req.Code, clock.UtcNow, null)
                   ?? throw new BusinessRuleException("That code didn't match. Check the time on your phone and try the newest code.");

        user.TwoFactorSecret = user.TwoFactorPendingSecret;
        user.TwoFactorPendingSecret = null;
        user.TwoFactorEnabled = true;
        user.TwoFactorEnabledAt = clock.UtcNow;
        user.TwoFactorLastStep = step;
        var codes = NewRecoveryCodes(user);
        await db.SaveChangesAsync(ct);
        return codes;
    }

    public async Task DisableAsync(DisableTwoFactorRequest req, CancellationToken ct)
    {
        var user = await MeAsync(ct);
        if (!user.TwoFactorEnabled) return;
        if (await IsRequiredAsync(user, ct))
            throw new BusinessRuleException("Your school requires two-step verification for your role. Ask an administrator to reset it if you lost your device.");
        if (!passwords.Verify(user.PasswordHash, req.Password, out _)) throw new BusinessRuleException("Password is incorrect.");
        if (!CheckCode(user, req.Code)) throw new BusinessRuleException("That code didn't match.");
        Clear(user);
        await db.SaveChangesAsync(ct);
    }

    public async Task<RecoveryCodes> RegenerateRecoveryCodesAsync(TwoFactorCodeRequest req, CancellationToken ct)
    {
        var user = await MeAsync(ct);
        if (!user.TwoFactorEnabled) throw new BusinessRuleException("Two-step verification is off.");
        if (!CheckCode(user, req.Code, allowRecovery: false)) throw new BusinessRuleException("That code didn't match.");
        var codes = NewRecoveryCodes(user);
        await db.SaveChangesAsync(ct);
        return codes;
    }

    /// <summary>Administrator reset for a user who lost their phone. Signs them out everywhere.</summary>
    public async Task AdminResetAsync(Guid userId, CancellationToken ct)
    {
        if (userId == caller.UserId) throw new BusinessRuleException("Use your own account security page to change your two-step verification.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct) ?? throw new NotFoundException("User");
        Clear(user);
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        var open = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in open) t.RevokedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(userId);
    }

    // ---------- used by sign-in ----------

    /// <summary>Checks an authenticator or recovery code, consuming it. Caller saves.</summary>
    public bool CheckCode(User user, string code, bool allowRecovery = true)
    {
        if (!user.TwoFactorEnabled || user.TwoFactorSecret is null) return false;
        var step = Totp.Verify(protector.Unprotect(user.TwoFactorSecret), code, clock.UtcNow, user.TwoFactorLastStep);
        if (step is not null) { user.TwoFactorLastStep = step; return true; }
        if (!allowRecovery) return false;

        var normal = new string(code.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        if (normal.Length != 10) return false;
        var hash = RecoveryHash(user.Id, normal);
        var idx = user.TwoFactorRecoveryHashes.FindIndex(h => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(h), Encoding.UTF8.GetBytes(hash)));
        if (idx < 0) return false;
        user.TwoFactorRecoveryHashes = user.TwoFactorRecoveryHashes.Where((_, i) => i != idx).ToList();   // new list so EF sees the change
        return true;
    }

    public async Task<bool> IsRequiredAsync(User user, CancellationToken ct)
    {
        if (user.IsPlatformAdmin) return options.RequireForSuperAdmin;
        var s = await settings.ForSchoolAsync(user.SchoolId, ct);
        if (s.TwoFactorRoles.Count == 0) return false;
        var roles = await db.UserRoles.IgnoreQueryFilters()
            .Where(ur => ur.UserId == user.Id && ur.SchoolId == user.SchoolId && ur.Role.SystemRole != null)
            .Select(ur => ur.Role.SystemRole!.Value).ToListAsync(ct);
        return roles.Any(s.TwoFactorRoles.Contains);
    }

    // ---------- helpers ----------

    private RecoveryCodes NewRecoveryCodes(User user)
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";   // no look-alikes (0/o, 1/l/i)
        var codes = new List<string>();
        var hashes = new List<string>();
        for (var i = 0; i < RecoveryCodeCount; i++)
        {
            var raw = new string(Enumerable.Range(0, 10).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
            codes.Add($"{raw[..5]}-{raw[5..]}");
            hashes.Add(RecoveryHash(user.Id, raw));
        }
        user.TwoFactorRecoveryHashes = hashes;
        return new RecoveryCodes(codes);
    }

    private string RecoveryHash(Guid userId, string normal) => secrets.Hash($"{userId}:recovery:{normal}");

    private static void Clear(User user)
    {
        user.TwoFactorEnabled = false;
        user.TwoFactorEnabledAt = null;
        user.TwoFactorSecret = null;
        user.TwoFactorPendingSecret = null;
        user.TwoFactorLastStep = null;
        user.TwoFactorRecoveryHashes = [];
    }

    private async Task<User> MeAsync(CancellationToken ct)
    {
        var id = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
        return await db.Users.IgnoreQueryFilters().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted, ct)
               ?? throw new UnauthorizedAppException("Not signed in.");
    }
}

// ============================================================ signed-in devices

public sealed class AccountSessionService(IAppDbContext db, ICurrentUser caller, IClock clock, ISessionInvalidator sessions)
{
    public async Task<IReadOnlyList<SessionItem>> ListAsync(CancellationToken ct)
    {
        var me = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
        var now = clock.UtcNow;
        var active = await db.RefreshTokens.AsNoTracking()
            .Where(t => t.UserId == me && t.RevokedAt == null && t.ExpiresAt > now)
            .Select(t => new { t.FamilyId, t.DeviceInfo, t.IpAddress, t.CreatedAt, t.ExpiresAt }).ToListAsync(ct);
        var families = active.Select(a => a.FamilyId).Distinct().ToList();
        var started = await db.RefreshTokens.AsNoTracking().Where(t => families.Contains(t.FamilyId))
            .GroupBy(t => t.FamilyId).Select(g => new { g.Key, At = g.Min(t => t.CreatedAt) }).ToDictionaryAsync(x => x.Key, x => x.At, ct);
        return active.GroupBy(a => a.FamilyId)
            .Select(g => g.OrderByDescending(a => a.CreatedAt).First())
            .Select(a => new SessionItem(a.FamilyId, a.DeviceInfo, a.IpAddress, started.GetValueOrDefault(a.FamilyId, a.CreatedAt), a.CreatedAt, a.ExpiresAt,
                a.FamilyId == caller.SessionId))
            .OrderByDescending(s => s.Current).ThenByDescending(s => s.LastActiveAt).ToList();
    }

    /// <summary>Ends one signed-in device. Its access token stops working on the next request.</summary>
    public async Task RevokeAsync(Guid sessionId, CancellationToken ct)
    {
        var me = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
        var tokens = await db.RefreshTokens.Where(t => t.UserId == me && t.FamilyId == sessionId && t.RevokedAt == null).ToListAsync(ct);
        if (tokens.Count == 0) throw new NotFoundException("Session");
        foreach (var t in tokens) t.RevokedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(me);
    }

    /// <summary>Ends every device except this one.</summary>
    public async Task<int> RevokeOthersAsync(CancellationToken ct)
    {
        var me = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
        var current = caller.SessionId;
        var tokens = await db.RefreshTokens.Where(t => t.UserId == me && t.RevokedAt == null && t.FamilyId != current).ToListAsync(ct);
        foreach (var t in tokens) t.RevokedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(me);
        return tokens.Select(t => t.FamilyId).Distinct().Count();
    }
}
