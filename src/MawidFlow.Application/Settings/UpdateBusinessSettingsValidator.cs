using System.Text.RegularExpressions;
using FluentValidation;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Settings;

/// <summary>
/// Validates <see cref="UpdateBusinessSettingsRequest"/> fields per FR-061 and SRS §8.2.
/// </summary>
public sealed partial class UpdateBusinessSettingsValidator : AbstractValidator<UpdateBusinessSettingsRequest>
{
    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex HexColorRegex();

    [GeneratedRegex(@"^[A-Z]{3}$", RegexOptions.CultureInvariant)]
    private static partial Regex CurrencyRegex();

    public UpdateBusinessSettingsValidator(ITimeZoneValidator timeZoneValidator)
    {
        RuleFor(x => x.NameAr)
            .Must(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        RuleFor(x => x.NameEn)
            .Must(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length is >= 2 and <= 100)
            .WithMessage("LENGTH_2_100");

        RuleFor(x => x.LogoUrl)
            .Cascade(CascadeMode.Stop)
            .Must(url => url!.Trim().Length <= 500)
            .WithMessage("LENGTH_MAX_500")
            .Must(IsValidHttpsUrl)
            .WithMessage("LOGO_URL_INVALID")
            .When(x => !string.IsNullOrWhiteSpace(x.LogoUrl));

        RuleFor(x => x.PrimaryColor)
            .Cascade(CascadeMode.Stop)
            .Must(color => !string.IsNullOrEmpty(color) && HexColorRegex().IsMatch(color))
            .WithMessage("COLOR_HEX_INVALID")
            .Must(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite)
            .WithMessage("COLOR_CONTRAST_LOW");

        RuleFor(x => x.TimeZoneId)
            .Must(tz => !string.IsNullOrWhiteSpace(tz)
                && tz.Length <= 64
                && timeZoneValidator.IsValidIanaTimeZone(tz))
            .WithMessage("TIMEZONE_INVALID");

        RuleFor(x => x.DefaultLocale)
            .Must(locale => locale is "ar" or "en")
            .WithMessage("LOCALE_INVALID");

        RuleFor(x => x.Currency)
            .Must(currency => !string.IsNullOrEmpty(currency) && CurrencyRegex().IsMatch(currency))
            .WithMessage("CURRENCY_INVALID");

        RuleFor(x => x.WhatsAppNumber)
            .Must(PhoneNormalizer.IsValidE164)
            .WithMessage("WHATSAPP_NUMBER_INVALID");

        RuleFor(x => x.CancellationCutoffHours)
            .InclusiveBetween(0, 168)
            .WithMessage("RANGE_0_168");

        RuleFor(x => x.TerminologyPreset)
            .IsInEnum()
            .WithMessage("TERMINOLOGY_PRESET_INVALID");

        RuleFor(x => x.RowVersion)
            .NotEqual(0u)
            .WithMessage("REQUIRED");
    }

    private static bool IsValidHttpsUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        return Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(uri.Host);
    }
}
