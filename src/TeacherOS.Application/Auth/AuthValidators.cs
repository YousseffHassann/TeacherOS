using FluentValidation;
using TeacherOS.Application.Common;

namespace TeacherOS.Application.Auth;

public static class PasswordRules
{
    /// <summary>Shared strength policy for register, reset and change flows.</summary>
    public static IRuleBuilderOptions<T, string> StrongPassword<T>(this IRuleBuilder<T, string> rule) => rule
        .NotEmpty()
        .MinimumLength(8).WithMessage(_ => ValidationMessages.L(
            "Password must be at least 8 characters.",
            "يجب ألا تقل كلمة المرور عن 8 أحرف."))
        .Matches("[A-Z]").WithMessage(_ => ValidationMessages.L(
            "Password must contain an uppercase letter.",
            "يجب أن تحتوي كلمة المرور على حرف كبير."))
        .Matches("[a-z]").WithMessage(_ => ValidationMessages.L(
            "Password must contain a lowercase letter.",
            "يجب أن تحتوي كلمة المرور على حرف صغير."))
        .Matches("[0-9]").WithMessage(_ => ValidationMessages.L(
            "Password must contain a digit.",
            "يجب أن تحتوي كلمة المرور على رقم."));
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.LastName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.TenantName).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Password).StrongPassword();
    }
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator()
    {
        RuleFor(x => x.NewPassword).StrongPassword();
        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x.Token)
                || (!string.IsNullOrWhiteSpace(x.Email) && !string.IsNullOrWhiteSpace(x.Code)))
            .WithMessage(_ => ValidationMessages.L(
                "Provide the reset link token, or your email and the reset code.",
                "أدخل رمز رابط إعادة التعيين، أو بريدك الإلكتروني ورمز إعادة التعيين."))
            .OverridePropertyName("Token");
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty();
        RuleFor(x => x.NewPassword).StrongPassword();
    }
}

public sealed class LoginRequestValidator : AbstractValidator<LoginRequest>
{
    public LoginRequestValidator()
    {
        RuleFor(x => x.Email).NotEmpty().EmailAddress();
        RuleFor(x => x.Password).NotEmpty();
    }
}

public sealed class RefreshRequestValidator : AbstractValidator<RefreshRequest>
{
    public RefreshRequestValidator()
    {
        RuleFor(x => x.RefreshToken).NotEmpty();
    }
}
