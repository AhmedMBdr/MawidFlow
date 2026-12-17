using FluentValidation;

namespace MawidFlow.Application.Catalog;

internal static class ServiceValidationRules
{
    internal static void Configure<T>(AbstractValidator<T> validator)
        where T : IServiceWriteRequest
    {
        validator.RuleFor(x => x.NameAr)
            .Must(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        validator.RuleFor(x => x.NameEn)
            .Must(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        validator.RuleFor(x => x.DescriptionAr)
            .Must(v => v!.Trim().Length <= 500)
            .WithMessage("LENGTH_MAX_500")
            .When(x => !string.IsNullOrWhiteSpace(x.DescriptionAr));

        validator.RuleFor(x => x.DescriptionEn)
            .Must(v => v!.Trim().Length <= 500)
            .WithMessage("LENGTH_MAX_500")
            .When(x => !string.IsNullOrWhiteSpace(x.DescriptionEn));

        validator.RuleFor(x => x.DurationMinutes)
            .InclusiveBetween(5, 480)
            .WithMessage("RANGE_5_480");

        validator.RuleFor(x => x.BufferMinutes)
            .InclusiveBetween(0, 120)
            .WithMessage("RANGE_0_120");

        validator.RuleFor(x => x.Price)
            .Cascade(CascadeMode.Stop)
            .InclusiveBetween(0m, 99999999.99m)
            .WithMessage("PRICE_INVALID")
            .Must(p => decimal.Round(p, 2) == p)
            .WithMessage("PRICE_SCALE_MAX_2");

        validator.RuleFor(x => x.DisplayOrder)
            .GreaterThanOrEqualTo(0)
            .WithMessage("MIN_0");
    }
}

/// <summary>
/// Validates <see cref="CreateServiceRequest"/> payloads per FR-019 and SRS §8.2.
/// </summary>
public sealed class CreateServiceValidator : AbstractValidator<CreateServiceRequest>
{
    public CreateServiceValidator() => ServiceValidationRules.Configure(this);
}

/// <summary>
/// Validates <see cref="UpdateServiceRequest"/> payloads per FR-019 and SRS §8.2.
/// </summary>
public sealed class UpdateServiceValidator : AbstractValidator<UpdateServiceRequest>
{
    public UpdateServiceValidator() => ServiceValidationRules.Configure(this);
}
