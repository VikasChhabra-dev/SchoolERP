using SchoolERP.Domain.Common;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Domain.Entities;

/// <summary>
/// A login. SchoolId is null only for platform Super Admins. Users are scoped by
/// SchoolId in the identity service rather than by the generic tenant filter, because
/// login must look a user up before the tenant is known.
/// </summary>
public class User : BaseEntity, ISoftDelete
{
    public Guid? SchoolId { get; set; }
    /// <summary>Platform Super Admin (SchoolId must be null). Never assignable through school APIs.</summary>
    public bool IsPlatformAdmin { get; set; }
    /// <summary>True until the user sets their own password (account activation via OTP).</summary>
    public bool MustSetPassword { get; set; }
    public string? Email { get; set; }
    public string? NormalizedEmail { get; set; }
    public string? Mobile { get; set; }                  // E.164, e.g. +919876543210
    public string PasswordHash { get; set; } = null!;
    public string FullName { get; set; } = null!;
    public string PreferredLanguage { get; set; } = "en";
    public bool IsActive { get; set; } = true;
    public bool EmailVerified { get; set; }
    public bool MobileVerified { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEndsAt { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N"); // rotate to revoke all tokens

    // Two-step verification (authenticator app, RFC 6238). Secrets are encrypted at rest.
    public bool TwoFactorEnabled { get; set; }
    public DateTime? TwoFactorEnabledAt { get; set; }
    public string? TwoFactorSecret { get; set; }
    /// <summary>Secret shown during setup; becomes TwoFactorSecret once a code from it is confirmed.</summary>
    public string? TwoFactorPendingSecret { get; set; }
    /// <summary>Last accepted 30-second time step, so a code can't be replayed.</summary>
    public long? TwoFactorLastStep { get; set; }
    /// <summary>Hashes of unused one-time recovery codes.</summary>
    public List<string> TwoFactorRecoveryHashes { get; set; } = [];
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }

    public ICollection<UserRole> UserRoles { get; set; } = new List<UserRole>();
}

/// <summary>Roles are per school so each school can tune permissions. System roles are seeded.</summary>
public class Role : TenantEntity
{
    public string Name { get; set; } = null!;
    public string NormalizedName { get; set; } = null!;
    public bool IsSystem { get; set; }
    public SystemRole? SystemRole { get; set; }          // set for the 10 built-in roles
    public string? Description { get; set; }
    public ICollection<RolePermission> RolePermissions { get; set; } = new List<RolePermission>();
}

/// <summary>Global catalogue of permission codes, e.g. "fees.collect", "attendance.edit".</summary>
public class Permission : BaseEntity
{
    public string Code { get; set; } = null!;
    public string Module { get; set; } = null!;
    public string Description { get; set; } = null!;
}

public class UserRole : TenantEntity
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public Guid? BranchId { get; set; }                  // null = all branches
}

public class RolePermission : BaseEntity
{
    public Guid RoleId { get; set; }
    public Role Role { get; set; } = null!;
    public Guid PermissionId { get; set; }
    public Permission Permission { get; set; } = null!;
}

/// <summary>Stored as a SHA-256 hash; rotated on every refresh, family revoked on reuse.</summary>
public class RefreshToken : BaseEntity
{
    public Guid UserId { get; set; }
    public User User { get; set; } = null!;
    public string TokenHash { get; set; } = null!;
    public Guid FamilyId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public string? DeviceInfo { get; set; }
    public string? IpAddress { get; set; }
}

public class OtpCode : BaseEntity
{
    public Guid? SchoolId { get; set; }
    public Guid? UserId { get; set; }
    public string Destination { get; set; } = null!;     // mobile or email
    public string Purpose { get; set; } = null!;         // login | reset | verify
    public string CodeHash { get; set; } = null!;
    public DateTime ExpiresAt { get; set; }
    public int Attempts { get; set; }
    public DateTime? ConsumedAt { get; set; }
}

public class LoginHistory : BaseEntity
{
    public Guid? UserId { get; set; }
    public string Identifier { get; set; } = null!;
    public bool Succeeded { get; set; }
    public string? FailureReason { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
}
