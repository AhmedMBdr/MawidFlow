using FluentValidation;

namespace MawidFlow.Application.Identity;

/// <summary>
/// Validates <see cref="CreateStaffUserRequest"/> payloads using stable message keys (FR-047, SRS §8.2).
/// </summary>
public sealed class CreateStaffUserValidator : AbstractValidator<CreateStaffUserRequest>
{
    public CreateStaffUserValidator()
    {
        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("REQUIRED")
            .MaximumLength(256).WithMessage("LENGTH_MAX_256")
            .EmailAddress().WithMessage("EMAIL_INVALID");

        RuleFor(x => x.FullName)
            .Must(v => v is not null && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        RuleFor(x => x.Role)
            .Must(r => r is not null && StaffRoles.All.Contains(r))
            .WithMessage("ROLE_INVALID");

        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("REQUIRED")
            .Length(8, 128).WithMessage("LENGTH_8_128");
    }
}

/// <summary>
/// Validates <see cref="UpdateStaffUserRequest"/> payloads using stable message keys (FR-047, SRS §8.2).
/// </summary>
public sealed class UpdateStaffUserValidator : AbstractValidator<UpdateStaffUserRequest>
{
    public UpdateStaffUserValidator()
    {
        RuleFor(x => x.FullName)
            .Must(v => v is not null && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        RuleFor(x => x.Role)
            .Must(r => r is not null && StaffRoles.All.Contains(r))
            .WithMessage("ROLE_INVALID");

        When(x => x.Email is not null, () =>
        {
            RuleFor(x => x.Email!)
                .Cascade(CascadeMode.Stop)
                .NotEmpty().WithMessage("EMAIL_INVALID")
                .MaximumLength(256).WithMessage("LENGTH_MAX_256")
                .EmailAddress().WithMessage("EMAIL_INVALID");
        });
    }
}

/// <summary>
/// Validates <see cref="ResetStaffPasswordRequest"/> payloads using stable message keys (FR-047, SRS §8.2).
/// </summary>
public sealed class ResetStaffPasswordValidator : AbstractValidator<ResetStaffPasswordRequest>
{
    public ResetStaffPasswordValidator()
    {
        RuleFor(x => x.Password)
            .Cascade(CascadeMode.Stop)
            .NotEmpty().WithMessage("REQUIRED")
            .Length(8, 128).WithMessage("LENGTH_8_128");
    }
}
