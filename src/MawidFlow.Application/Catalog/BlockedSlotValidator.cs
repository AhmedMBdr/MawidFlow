using System.Globalization;
using FluentValidation;

namespace MawidFlow.Application.Catalog;

/// <summary>
/// Validates <see cref="CreateBlockedSlotRequest"/> payloads per FR-022 and SRS §8.2.
/// </summary>
public sealed class BlockedSlotValidator : AbstractValidator<CreateBlockedSlotRequest>
{
    public BlockedSlotValidator()
    {
        RuleFor(x => x.ProviderId)
            .Must(id => id != Guid.Empty)
            .WithMessage("UUID_INVALID")
            .When(x => x.ProviderId.HasValue);

        RuleFor(x => x.StartLocal)
            .Must(v => TryParseLocalDateTime(v, out _))
            .WithMessage("DATETIME_LOCAL_INVALID");

        RuleFor(x => x.EndLocal)
            .Cascade(CascadeMode.Stop)
            .Must(v => TryParseLocalDateTime(v, out _))
            .WithMessage("DATETIME_LOCAL_INVALID")
            .Must((request, endLocal) =>
                !TryParseLocalDateTime(request.StartLocal, out var start)
                || (TryParseLocalDateTime(endLocal, out var end) && end > start))
            .WithMessage("END_BEFORE_START");

        RuleFor(x => x.Reason)
            .Must(v => v!.Trim().Length <= 200)
            .WithMessage("LENGTH_MAX_200")
            .When(x => !string.IsNullOrWhiteSpace(x.Reason));
    }

    internal static bool TryParseLocalDateTime(string? value, out DateTime parsed)
    {
        if (value is { Length: 16 }
            && DateTime.TryParseExact(
                value,
                "yyyy-MM-dd'T'HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out parsed))
        {
            return true;
        }

        parsed = default;
        return false;
    }
}
