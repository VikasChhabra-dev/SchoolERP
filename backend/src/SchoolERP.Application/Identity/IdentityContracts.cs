using FluentValidation;
using SchoolERP.Application.Auth;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Identity;

// ---------- Schools (platform onboarding) ----------

public sealed record CreateSchoolRequest(
    string Code, string Name, Board Board, string AddressLine1, string? AddressLine2, string City, string State,
    string PostalCode, string Phone, string Email, string? AffiliationNumber,
    string AdminFullName, string? AdminEmail, string? AdminMobile, string? AdminPassword);

public sealed record SchoolSummary(Guid Id, string Code, string Name, Board Board, string City, string State, bool IsActive, DateTime CreatedAt);
public sealed record CreateSchoolResponse(SchoolSummary School, Guid AdminUserId, bool AdminMustSetPassword);

public sealed class CreateSchoolRequestValidator : AbstractValidator<CreateSchoolRequest>
{
    public CreateSchoolRequestValidator()
    {
        RuleFor(x => x.Code).NotEmpty().Length(3, 20).Matches("^[A-Za-z0-9-]+$")
            .WithMessage("Code may contain letters, digits and hyphens only.");
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Board).IsInEnum();
        RuleFor(x => x.AddressLine1).NotEmpty().MaximumLength(300);
        RuleFor(x => x.City).NotEmpty().MaximumLength(100);
        RuleFor(x => x.State).NotEmpty().MaximumLength(100);
        RuleFor(x => x.PostalCode).NotEmpty().Matches("^[1-9][0-9]{5}$").WithMessage("Enter a 6-digit PIN code.");
        RuleFor(x => x.Phone).NotEmpty().MaximumLength(20);
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.AdminFullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.AdminEmail) || !string.IsNullOrWhiteSpace(x.AdminMobile))
            .WithMessage("Provide the admin's email or mobile number.");
        RuleFor(x => x.AdminEmail).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.AdminEmail));
        RuleFor(x => x.AdminMobile).Must(m => Common.Identifiers.NormalizeMobile(m) is not null)
            .When(x => !string.IsNullOrWhiteSpace(x.AdminMobile)).WithMessage("Enter a valid mobile number.");
        RuleFor(x => x.AdminPassword!).StrongPassword().When(x => !string.IsNullOrEmpty(x.AdminPassword));
    }
}

// ---------- Users ----------

public sealed record UserListQuery : Common.PageQuery
{
    public Guid? RoleId { get; init; }
    public bool? IsActive { get; init; }
}

public sealed record RoleRef(Guid Id, string Name, SystemRole? SystemRole);

public sealed record UserListItem(Guid Id, string FullName, string? Email, string? Mobile, bool IsActive,
    bool IsLockedOut, DateTime? LastLoginAt, IReadOnlyList<RoleRef> Roles, bool TwoFactorEnabled = false);

public sealed record UserDetail(Guid Id, string FullName, string? Email, string? Mobile, bool IsActive, bool IsLockedOut,
    bool MustSetPassword, bool EmailVerified, bool MobileVerified, string PreferredLanguage,
    DateTime? LastLoginAt, DateTime CreatedAt, IReadOnlyList<RoleRef> Roles, bool TwoFactorEnabled = false);

/// <param name="InitialPassword">Optional. If omitted the user activates the account with an OTP.</param>
public sealed record CreateUserRequest(string FullName, string? Email, string? Mobile, IReadOnlyList<Guid> RoleIds,
    string? InitialPassword, string? PreferredLanguage);

public sealed record UpdateUserRequest(string FullName, string? Email, string? Mobile, string? PreferredLanguage);
public sealed record SetUserRolesRequest(IReadOnlyList<Guid> RoleIds);
public sealed record LoginHistoryItem(DateTime At, bool Succeeded, string? FailureReason, string? IpAddress, string? UserAgent);

public static class SupportedLanguages
{
    public static readonly string[] All = ["en", "hi"];
}

public sealed class CreateUserRequestValidator : AbstractValidator<CreateUserRequest>
{
    public CreateUserRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.Email) || !string.IsNullOrWhiteSpace(x.Mobile))
            .WithMessage("Provide an email or mobile number.");
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Mobile).Must(m => Common.Identifiers.NormalizeMobile(m) is not null)
            .When(x => !string.IsNullOrWhiteSpace(x.Mobile)).WithMessage("Enter a valid mobile number.");
        RuleFor(x => x.RoleIds).NotEmpty().WithMessage("Assign at least one role.");
        RuleFor(x => x.InitialPassword!).StrongPassword().When(x => !string.IsNullOrEmpty(x.InitialPassword));
        RuleFor(x => x.PreferredLanguage).Must(l => SupportedLanguages.All.Contains(l)).When(x => x.PreferredLanguage is not null);
    }
}

public sealed class UpdateUserRequestValidator : AbstractValidator<UpdateUserRequest>
{
    public UpdateUserRequestValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.Email) || !string.IsNullOrWhiteSpace(x.Mobile))
            .WithMessage("Provide an email or mobile number.");
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Mobile).Must(m => Common.Identifiers.NormalizeMobile(m) is not null)
            .When(x => !string.IsNullOrWhiteSpace(x.Mobile)).WithMessage("Enter a valid mobile number.");
        RuleFor(x => x.PreferredLanguage).Must(l => SupportedLanguages.All.Contains(l)).When(x => x.PreferredLanguage is not null);
    }
}

public sealed class SetUserRolesRequestValidator : AbstractValidator<SetUserRolesRequest>
{
    public SetUserRolesRequestValidator() => RuleFor(x => x.RoleIds).NotEmpty().WithMessage("Assign at least one role.");
}

// ---------- Roles & permissions ----------

public sealed record PermissionItem(string Code, string Module, string Description);
public sealed record RoleItem(Guid Id, string Name, string? Description, bool IsSystem, SystemRole? SystemRole,
    int UserCount, IReadOnlyList<string> Permissions);
public sealed record CreateRoleRequest(string Name, string? Description, IReadOnlyList<string> Permissions);
public sealed record UpdateRoleRequest(string Name, string? Description);
public sealed record SetRolePermissionsRequest(IReadOnlyList<string> Permissions);

public sealed class CreateRoleRequestValidator : AbstractValidator<CreateRoleRequest>
{
    public CreateRoleRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Description).MaximumLength(300);
        RuleFor(x => x.Permissions).NotNull();
    }
}

public sealed class UpdateRoleRequestValidator : AbstractValidator<UpdateRoleRequest>
{
    public UpdateRoleRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(80);
        RuleFor(x => x.Description).MaximumLength(300);
    }
}
