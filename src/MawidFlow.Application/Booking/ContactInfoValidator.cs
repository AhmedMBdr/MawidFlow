using FluentValidation;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Booking;

/// <summary>
/// Validates customer contact fields for public and walk-in bookings (FR-011).
/// </summary>
public sealed class ContactInfoValidator : AbstractValidator<ContactInfo>
{
    public ContactInfoValidator()
    {
        RuleFor(x => x.FullName)
            .NotEmpty()
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length is >= 2 and <= 100)
            .WithMessage("Full name must be between 2 and 100 characters after trimming.");

        RuleFor(x => x.PhoneCountryCode)
            .NotEmpty()
            .Must(code => code is not null && PhoneNormalizer.AllowedCountryCodes.Contains(code))
            .WithMessage("Unsupported phone country code.");

        RuleFor(x => x.PhoneNational)
            .NotEmpty()
            .Must((info, national, context) =>
            {
                if (string.IsNullOrEmpty(info.PhoneCountryCode)
                    || !PhoneNormalizer.AllowedCountryCodes.Contains(info.PhoneCountryCode))
                {
                    return true;
                }

                if (PhoneNormalizer.TryNormalize(info.PhoneCountryCode, national, out _, out var errorMessage))
                {
                    return true;
                }

                context.MessageFormatter.AppendArgument("Reason", errorMessage ?? "Invalid national phone number.");
                return false;
            })
            .WithMessage("{Reason}");

        RuleFor(x => x.Email)
            .MaximumLength(254)
            .EmailAddress()
            .Must(email => email is null || !email.Any(char.IsWhiteSpace))
            .WithMessage("Email must be a valid email address.")
            .When(x => !string.IsNullOrEmpty(x.Email));

        RuleFor(x => x.PreferredLocale)
            .NotEmpty()
            .Must(locale => locale is "ar" or "en")
            .WithMessage("Preferred locale must be 'ar' or 'en'.");
    }
}
