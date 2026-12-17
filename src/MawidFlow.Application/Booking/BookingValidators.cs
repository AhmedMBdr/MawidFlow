using System.Linq.Expressions;
using FluentValidation;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Booking;

internal static class BookingValidationRules
{
    internal static void ConfigurePhoneLast4<T>(
        AbstractValidator<T> validator,
        Expression<Func<T, string>> selector)
    {
        validator.RuleFor(selector)
            .Cascade(CascadeMode.Stop)
            .Must(v => !string.IsNullOrWhiteSpace(v))
            .WithMessage("REQUIRED")
            .Must(v => !string.IsNullOrEmpty(v) && v.Length == 4 && v.All(char.IsAsciiDigit))
            .WithMessage("PHONE_LAST4_INVALID");
    }
}

/// <summary>
/// Validates <see cref="CreatePublicBookingRequest"/> payloads per FR-011 and SRS §8.2.
/// </summary>
public sealed class CreatePublicBookingValidator : AbstractValidator<CreatePublicBookingRequest>
{
    public CreatePublicBookingValidator()
    {
        RuleFor(x => x.ServiceId)
            .NotEmpty()
            .WithMessage("UUID_INVALID");

        RuleFor(x => x.ProviderId)
            .NotEmpty()
            .WithMessage("UUID_INVALID");

        RuleFor(x => x.StartUtc)
            .NotEmpty()
            .WithMessage("REQUIRED");

        RuleFor(x => x.FullName)
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        RuleFor(x => x.PhoneCountryCode)
            .Must(code => !string.IsNullOrEmpty(code) && PhoneNormalizer.AllowedCountryCodes.Contains(code))
            .WithMessage("COUNTRY_CODE_INVALID");

        RuleFor(x => x.PhoneNational)
            .Must((req, national) =>
            {
                if (string.IsNullOrWhiteSpace(national))
                {
                    return false;
                }

                if (string.IsNullOrEmpty(req.PhoneCountryCode)
                    || !PhoneNormalizer.AllowedCountryCodes.Contains(req.PhoneCountryCode))
                {
                    return true;
                }

                return PhoneNormalizer.TryNormalize(req.PhoneCountryCode, national, out _, out _);
            })
            .WithMessage("PHONE_INVALID");

        RuleFor(x => x.Email)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(254)
            .WithMessage("LENGTH_MAX_254")
            .EmailAddress()
            .WithMessage("EMAIL_INVALID")
            .Must(email => email is null || !email.Any(char.IsWhiteSpace))
            .WithMessage("EMAIL_INVALID")
            .When(x => !string.IsNullOrEmpty(x.Email));

        RuleFor(x => x.PreferredLocale)
            .Must(locale => locale is "ar" or "en")
            .WithMessage("LOCALE_INVALID");
    }
}

/// <summary>
/// Validates <see cref="LookupPublicBookingRequest"/> payloads per FR-016 and SRS §8.2.
/// </summary>
public sealed class LookupPublicBookingValidator : AbstractValidator<LookupPublicBookingRequest>
{
    public LookupPublicBookingValidator()
    {
        RuleFor(x => x.ReferenceCode)
            .Cascade(CascadeMode.Stop)
            .Must(v => !string.IsNullOrWhiteSpace(v))
            .WithMessage("REQUIRED")
            .Must(v => v!.Trim().Length <= 32)
            .WithMessage("LENGTH_MAX_32");

        BookingValidationRules.ConfigurePhoneLast4(this, x => x.PhoneLast4);
    }
}

/// <summary>
/// Validates <see cref="CancelPublicBookingRequest"/> payloads per FR-017 and SRS §8.2.
/// </summary>
public sealed class CancelPublicBookingValidator : AbstractValidator<CancelPublicBookingRequest>
{
    public CancelPublicBookingValidator()
    {
        BookingValidationRules.ConfigurePhoneLast4(this, x => x.PhoneLast4);

        RuleFor(x => x.Reason)
            .Must(v => v!.Trim().Length <= 500)
            .WithMessage("LENGTH_MAX_500")
            .When(x => !string.IsNullOrWhiteSpace(x.Reason));
    }
}
