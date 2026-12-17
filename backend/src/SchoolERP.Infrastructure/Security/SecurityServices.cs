using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Infrastructure.Security;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "schoolerp";
    public string Audience { get; set; } = "schoolerp-clients";
    /// <summary>At least 32 bytes. Supplied via environment/secret store (Jwt__SigningKey), never committed.</summary>
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 15;

    public SymmetricSecurityKey Key()
    {
        var bytes = Encoding.UTF8.GetBytes(SigningKey);
        if (bytes.Length < 32) throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");
        return new SymmetricSecurityKey(bytes);
    }
}

public sealed class SecurityOptions
{
    public const string Section = "Security";
    /// <summary>HMAC key for hashing refresh tokens and OTPs. At least 32 bytes; from the secret store.</summary>
    public string TokenHashKey { get; set; } = "";
}

/// <summary>ASP.NET Core Identity's PBKDF2 hasher (HMAC-SHA512, 100k iterations, per-password salt).</summary>
public sealed class PasswordHasherService : IPasswordHasherService
{
    private readonly PasswordHasher<User> _hasher = new();
    private static readonly User Dummy = new();

    public string Hash(string password) => _hasher.HashPassword(Dummy, password);

    public bool Verify(string hash, string password, out bool needsRehash)
    {
        needsRehash = false;
        try
        {
            var result = _hasher.VerifyHashedPassword(Dummy, hash, password);
            needsRehash = result == PasswordVerificationResult.SuccessRehashNeeded;
            return result != PasswordVerificationResult.Failed;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

public sealed class SecretHasher : ISecretHasher
{
    private readonly byte[] _key;

    public SecretHasher(IOptions<SecurityOptions> options)
    {
        _key = Encoding.UTF8.GetBytes(options.Value.TokenHashKey);
        if (_key.Length < 32) throw new InvalidOperationException("Security:TokenHashKey must be at least 32 bytes.");
    }

    public string Hash(string value) => Convert.ToHexString(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(value)));

    public string NewRandomToken(int bytes = 32) => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(bytes));

    public string NewNumericCode(int digits = 6) =>
        RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, digits)).ToString($"D{digits}");
}

public sealed class JwtAccessTokenService(IOptions<JwtOptions> options, IClock clock) : IAccessTokenService
{
    public AccessToken Create(User user, IReadOnlyCollection<string> roles, IReadOnlyCollection<string> permissions,
        Guid? sessionId = null, bool twoFactorSetupRequired = false)
    {
        var o = options.Value;
        var expires = clock.UtcNow.AddMinutes(o.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(JwtRegisteredClaimNames.Name, user.FullName),
            new("stamp", user.SecurityStamp),
            new("lang", user.PreferredLanguage),
        };
        if (user.SchoolId is { } school) claims.Add(new Claim("school_id", school.ToString()));
        if (sessionId is { } sid) claims.Add(new Claim("sid", sid.ToString()));
        if (twoFactorSetupRequired) claims.Add(new Claim("mfa", "setup"));
        claims.AddRange(roles.Select(r => new Claim("role", r)));
        claims.AddRange(permissions.Select(p => new Claim("perm", p)));

        var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = clock.UtcNow,
            NotBefore = clock.UtcNow,
            Expires = expires,
            SigningCredentials = new SigningCredentials(o.Key(), SecurityAlgorithms.HmacSha256)
        });
        return new AccessToken(token, expires);
    }
}

/// <summary>Development OTP delivery: writes the code to the server log. Replaced by SMS/email in Phase 12.</summary>
public sealed class LoggingOtpSender(ILogger<LoggingOtpSender> logger) : IOtpSender
{
    public Task SendAsync(Guid? schoolId, string destination, string code, string purpose, CancellationToken ct)
    {
        var masked = destination.Length > 4 ? new string('*', destination.Length - 4) + destination[^4..] : "****";
        logger.LogWarning("DEV OTP for {Destination} ({Purpose}): {Code}", masked, purpose, code);
        return Task.CompletedTask;
    }
}
