using System.Collections.Frozen;
using System.Text.RegularExpressions;
using MawidFlow.Domain.Common;

namespace MawidFlow.Domain.ValueRules;

/// <summary>
/// Normalizes and validates E.164 phone numbers for supported MawidFlow target markets (FR-011).
/// </summary>
public static partial class PhoneNormalizer
{
    public static IReadOnlySet<string> AllowedCountryCodes { get; } = new[]
    {
        "+20", "+966", "+971", "+965", "+974", "+973", "+968", "+962", "+44", "+1"
    }.ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex(@"^\+[1-9][0-9]{7,14}$", RegexOptions.CultureInvariant)]
    private static partial Regex E164Regex();

    public static bool TryNormalize(
        string? countryCode,
        string? nationalNumber,
        out string normalized,
        out string? errorMessage)
    {
        if (string.IsNullOrEmpty(countryCode) || !AllowedCountryCodes.Contains(countryCode))
        {
            normalized = string.Empty;
            errorMessage = "Unsupported phone country code.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(nationalNumber))
        {
            normalized = string.Empty;
            errorMessage = "National phone number is required.";
            return false;
        }

        var cleaned = nationalNumber
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal);

        if (cleaned.Length == 0)
        {
            normalized = string.Empty;
            errorMessage = "National phone number is required.";
            return false;
        }

        foreach (var c in cleaned)
        {
            if (c is < '0' or > '9')
            {
                normalized = string.Empty;
                errorMessage = "National phone number must contain ASCII digits only.";
                return false;
            }
        }

        // Strip at most one leading '0' per FR-011.
        if (cleaned[0] == '0')
        {
            cleaned = cleaned[1..];
        }

        if (cleaned.Length == 0)
        {
            normalized = string.Empty;
            errorMessage = "National phone number is invalid.";
            return false;
        }

        var candidate = string.Concat(countryCode, cleaned);
        if (!E164Regex().IsMatch(candidate))
        {
            normalized = string.Empty;
            errorMessage = "Phone number must be a valid E.164 number with 8 to 15 digits.";
            return false;
        }

        normalized = candidate;
        errorMessage = null;
        return true;
    }

    public static string Normalize(string countryCode, string nationalNumber)
    {
        if (!TryNormalize(countryCode, nationalNumber, out var normalized, out var errorMessage))
        {
            throw new DomainException(DomainErrors.ValidationFailed(errorMessage!));
        }

        return normalized;
    }

    public static bool IsValidE164(string? phone) =>
        !string.IsNullOrEmpty(phone) && E164Regex().IsMatch(phone);

    public static string ToWhatsAppDigits(string normalizedE164)
    {
        if (!IsValidE164(normalizedE164))
        {
            throw new ArgumentException("Phone number must be in valid E.164 format.", nameof(normalizedE164));
        }

        return normalizedE164[1..];
    }

    public static string ExtractLast4(string normalizedE164)
    {
        if (!IsValidE164(normalizedE164))
        {
            throw new ArgumentException("Phone number must be in valid E.164 format.", nameof(normalizedE164));
        }

        return normalizedE164[^4..];
    }
}
