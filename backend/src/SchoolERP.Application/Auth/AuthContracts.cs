using FluentValidation;

namespace SchoolERP.Application.Auth;

/// <param name="SchoolCode">School login code. Leave empty only for platform Super Admin login.</param>
/// <param name="Identifier">Email address or mobile number.</param>
public sealed record LoginRequest(string? SchoolCode, string Identifier, string Password, string? DeviceInfo = null);
public sealed record OtpRequest(string? SchoolCode, string Identifier, string Purpose);
public sealed record OtpLoginRequest(string? SchoolCode, string Identifier, string Code, string? DeviceInfo = null);
public sealed record ResetPasswordRequest(string? SchoolCode, string Identifier, string Code, string NewPassword);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);
public sealed record RefreshRequest(string RefreshToken, string? DeviceInfo = null);
public sealed record LogoutRequest(string RefreshToken);

public sealed record AuthResponse(
    string AccessToken, DateTime AccessTokenExpiresAt,
    string RefreshToken, DateTime RefreshTokenExpiresAt,
    UserProfile User);

public sealed record UserProfile(
    Guid Id, string FullName, string? Email, string? Mobile,
    Guid? SchoolId, string? SchoolCode, string? SchoolName,
    IReadOnlyCollection<string> Roles, IReadOnlyCollection<string> Permissions,
    bool IsSuperAdmin, bool MustSetPassword, string PreferredLanguage,
    bool TwoFactorEnabled = false, bool TwoFactorSetupRequired = false);

public static class OtpPurposes
{
    public const string Login = "login";
    /// <summary>Forgot password and first-time account activation use the same flow.</summary>
    public const string ResetPassword = "reset";
    public static readonly string[] All = [Login, ResetPassword];
}

public static class PasswordRules
{
    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().MinimumLength(8).MaximumLength(128)
            .Matches("[A-Za-z]").WithMessage("Password must contain a letter.")
            .Matches("[0-9]").WithMessage("Password must contain a digit.");
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Identifier).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(128);
        RuleFor(x => x.SchoolCode).MaximumLength(50);
    }
}

public sealed class OtpRequestValidator : AbstractValidator<OtpRequest>
{
    public OtpRequestValidator()
    {
        RuleFor(x => x.Identifier).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Purpose).Must(p => OtpPurposes.All.Contains(p)).WithMessage("Purpose must be 'login' or 'reset'.");
    }
}

public sealed class OtpLoginRequestValidator : AbstractValidator<OtpLoginRequest>
{
    public OtpLoginRequestValidator()
    {
        RuleFor(x => x.Identifier).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Code).NotEmpty().Length(6).Matches("^[0-9]+$");
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.Identifier).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Code).NotEmpty().Length(6).Matches("^[0-9]+$");
        RuleFor(x => x.NewPassword).StrongPassword();
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.NewPassword).StrongPassword().NotEqual(x => x.CurrentPassword)
            .WithMessage("New password must be different from the current password.");
    }
}

public sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator() => RuleFor(x => x.RefreshToken).NotEmpty().MaximumLength(200);
}
