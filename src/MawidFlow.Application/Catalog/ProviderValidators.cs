using FluentValidation;

namespace MawidFlow.Application.Catalog;

internal static class ProviderValidationRules
{
    internal static void Configure<T>(AbstractValidator<T> validator)
        where T : IProviderWriteRequest
    {
        validator.RuleFor(x => x.NameAr)
            .Must(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        validator.RuleFor(x => x.NameEn)
            .Must(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        validator.RuleFor(x => x.SpecialtyAr)
            .Must(v => v!.Trim().Length <= 100)
            .WithMessage("LENGTH_MAX_100")
            .When(x => !string.IsNullOrWhiteSpace(x.SpecialtyAr));

        validator.RuleFor(x => x.SpecialtyEn)
            .Must(v => v!.Trim().Length <= 100)
            .WithMessage("LENGTH_MAX_100")
            .When(x => !string.IsNullOrWhiteSpace(x.SpecialtyEn));

        validator.RuleFor(x => x.DisplayOrder)
            .GreaterThanOrEqualTo(0)
            .WithMessage("MIN_0");

        validator.RuleFor(x => x.UserId)
            .Must(id => id != Guid.Empty)
            .WithMessage("UUID_INVALID")
            .When(x => x.UserId.HasValue);
    }
}

/// <summary>
/// Validates <see cref="CreateProviderRequest"/> payloads per FR-020 and SRS §8.2.
/// </summary>
public sealed class CreateProviderValidator : AbstractValidator<CreateProviderRequest>
{
    public CreateProviderValidator() => ProviderValidationRules.Configure(this);
}

/// <summary>
/// Validates <see cref="UpdateProviderRequest"/> payloads per FR-020 and SRS §8.2.
/// </summary>
public sealed class UpdateProviderValidator : AbstractValidator<UpdateProviderRequest>
{
    public UpdateProviderValidator() => ProviderValidationRules.Configure(this);
}

/// <summary>
/// Validates <see cref="ReplaceProviderServicesRequest"/> payloads per FR-020 and SRS §8.2.
/// </summary>
public sealed class ReplaceProviderServicesValidator : AbstractValidator<ReplaceProviderServicesRequest>
{
    public ReplaceProviderServicesValidator()
    {
        RuleFor(x => x.ServiceIds)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .WithMessage("REQUIRED")
            .Must(ids => ids.All(id => id != Guid.Empty))
            .WithMessage("UUID_INVALID");
    }
}
