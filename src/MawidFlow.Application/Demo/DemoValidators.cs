using FluentValidation;

namespace MawidFlow.Application.Demo;

/// <summary>
/// Validates <see cref="DemoLoginRequest"/> enum values with stable error codes.
/// </summary>
public sealed class DemoLoginRequestValidator : AbstractValidator<DemoLoginRequest>
{
    public DemoLoginRequestValidator()
    {
        RuleFor(x => x.Persona)
            .IsInEnum()
            .WithErrorCode("PERSONA_INVALID")
            .WithMessage("PERSONA_INVALID");
    }
}

/// <summary>
/// Validates <see cref="DemoResetRequest"/> enum values with stable error codes.
/// </summary>
public sealed class DemoResetRequestValidator : AbstractValidator<DemoResetRequest>
{
    public DemoResetRequestValidator()
    {
        RuleFor(x => x.Profile)
            .IsInEnum()
            .WithErrorCode("PROFILE_INVALID")
            .WithMessage("PROFILE_INVALID");
    }
}
