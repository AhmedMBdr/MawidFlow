using FluentValidation;

namespace MawidFlow.Application.Identity;

/// <summary>
/// Validates <see cref="LoginRequest"/> fields using stable message keys (SRS §8.2).
/// </summary>
public sealed class LoginValidator : AbstractValidator<LoginRequest>
{
    public LoginValidator()
    {
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("REQUIRED")
            .MaximumLength(256).WithMessage("LENGTH_MAX_256")
            .EmailAddress().WithMessage("EMAIL_INVALID");

        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("REQUIRED")
            .MaximumLength(128).WithMessage("LENGTH_MAX_128");
    }
}
