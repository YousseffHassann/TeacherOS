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
        RuleFor(x => x.FirstNameAr).NotEmpty().MaximumLength(100)
            .Matches(@"[؀-ۿ]").WithMessage(_ => ValidationMessages.L(
                "Your Arabic first name must be written in Arabic.",
                "يجب كتابة الاسم الأول بالعربية بأحرف عربية."));
        RuleFor(x => x.LastNameAr).NotEmpty().MaximumLength(100)
            .Matches(@"[؀-ۿ]").WithMessage(_ => ValidationMessages.L(
                "Your Arabic last name must be written in Arabic.",
                "يجب كتابة اسم العائلة بالعربية بأحرف عربية."));
        RuleFor(x => x.Email).NotEmpty().EmailAddress().MaximumLength(256);
        // English name drives the login/email domain, so it must carry Latin letters.
        RuleFor(x => x.TenantName).NotEmpty().MaximumLength(200)
            .Matches("[A-Za-z]").WithMessage(_ => ValidationMessages.L(
                "The English center name must include Latin letters — it forms the students' login domain.",
                "يجب أن يحتوي اسم السنتر بالإنجليزية على حروف لاتينية — فهو يُكوِّن نطاق تسجيل دخول الطلاب."));
        RuleFor(x => x.TenantNameAr).NotEmpty().MaximumLength(200)
            .Matches(@"[؀-ۿ]").WithMessage(_ => ValidationMessages.L(
                "The Arabic center name must be written in Arabic.",
                "يجب كتابة اسم السنتر بالعربية بأحرف عربية."));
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

public sealed class ChangeEmailRequestValidator : AbstractValidator<ChangeEmailRequest>
{
    public ChangeEmailRequestValidator()
    {
        RuleFor(x => x.NewEmail).NotEmpty().EmailAddress().MaximumLength(256);
        RuleFor(x => x.CurrentPassword).NotEmpty();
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
