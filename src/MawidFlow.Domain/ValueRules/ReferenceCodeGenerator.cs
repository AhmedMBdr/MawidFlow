using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace MawidFlow.Domain.ValueRules;

/// <summary>
/// Cryptographically random reference code generator stamped with the business-local year (FR-014).
/// </summary>
public sealed partial class ReferenceCodeGenerator : IReferenceCodeGenerator
{
    [GeneratedRegex(@"^MWF-[0-9]{4}-[0-9]{4}$", RegexOptions.CultureInvariant)]
    private static partial Regex ReferenceCodeRegex();

    public string Generate(DateTime utcNow, TimeZoneInfo businessTimeZone)
    {
        ArgumentNullException.ThrowIfNull(businessTimeZone);

        if (utcNow.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("utcNow must have DateTimeKind.Utc.", nameof(utcNow));
        }

        var businessLocal = TimeZoneInfo.ConvertTimeFromUtc(utcNow, businessTimeZone);
        return GenerateForYear(businessLocal.Year);
    }

    public string GenerateForYear(int businessLocalYear)
    {
        if (businessLocalYear is < 1000 or > 9999)
        {
            throw new ArgumentOutOfRangeException(
                nameof(businessLocalYear),
                businessLocalYear,
                "Business local year must be between 1000 and 9999.");
        }

        var suffix = RandomNumberGenerator.GetInt32(1000, 10000);
        return string.Create(CultureInfo.InvariantCulture, $"MWF-{businessLocalYear:D4}-{suffix:D4}");
    }

    public static bool IsValid(string? referenceCode) =>
        !string.IsNullOrEmpty(referenceCode) && ReferenceCodeRegex().IsMatch(referenceCode);
}
