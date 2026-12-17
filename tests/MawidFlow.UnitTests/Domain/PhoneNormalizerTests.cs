using MawidFlow.Domain.Common;
using MawidFlow.Domain.ValueRules;
using Xunit;

namespace MawidFlow.UnitTests.Domain;

public sealed class PhoneNormalizerTests
{
    [Fact]
    public void AllowedCountryCodes_ContainsExactlyTenExpectedCodes()
    {
        var expected = new[] { "+20", "+966", "+971", "+965", "+974", "+973", "+968", "+962", "+44", "+1" };

        Assert.Equal(10, PhoneNormalizer.AllowedCountryCodes.Count);
        foreach (var code in expected)
        {
            Assert.Contains(code, PhoneNormalizer.AllowedCountryCodes);
        }
    }

    [Theory]
    [InlineData("+20", "01001234567", "+201001234567")]
    [InlineData("+20", "0100-123 4567", "+201001234567")]
    [InlineData("+966", "0501234567", "+966501234567")]
    [InlineData("+971", "050 123-4567", "+971501234567")]
    [InlineData("+965", "50123456", "+96550123456")]
    [InlineData("+974", "33123456", "+97433123456")]
    [InlineData("+973", "36123456", "+97336123456")]
    [InlineData("+968", "91234567", "+96891234567")]
    [InlineData("+962", "0791234567", "+962791234567")]
    [InlineData("+44", "07700900123", "+447700900123")]
    [InlineData("+1", "4155552671", "+14155552671")]
    public void TryNormalize_AllAllowedCountryCodesAndFormattedNumbers_ReturnsTrueAndNormalizedE164(
        string countryCode,
        string nationalNumber,
        string expected)
    {
        var ok = PhoneNormalizer.TryNormalize(countryCode, nationalNumber, out var normalized, out var errorMessage);

        Assert.True(ok);
        Assert.Equal(expected, normalized);
        Assert.Null(errorMessage);
    }

    [Fact]
    public void TryNormalize_MultipleLeadingZeros_StripsOnlyOneLeadingZero()
    {
        var ok = PhoneNormalizer.TryNormalize("+20", "001001234567", out var normalized, out var errorMessage);

        Assert.True(ok);
        Assert.Equal("+2001001234567", normalized);
        Assert.Null(errorMessage);
    }

    [Theory]
    [InlineData("+20", "0")]
    [InlineData("+20", "   ---  ")]
    [InlineData("+20", "")]
    [InlineData("+20", null)]
    [InlineData("+20", "٠١٠٠١٢٣٤٥٦٧")]
    [InlineData("+20", "100abc1234")]
    [InlineData("+20", "(100)1234567")]
    [InlineData("+33", "612345678")]
    [InlineData("+91", "9876543210")]
    [InlineData("", "1001234567")]
    [InlineData(null, "1001234567")]
    public void TryNormalize_InvalidInputs_ReturnsFalseWithError(string? countryCode, string? nationalNumber)
    {
        var ok = PhoneNormalizer.TryNormalize(countryCode, nationalNumber, out var normalized, out var errorMessage);

        Assert.False(ok);
        Assert.Equal(string.Empty, normalized);
        Assert.False(string.IsNullOrWhiteSpace(errorMessage));
    }

    [Theory]
    [InlineData("+1", "234567", false, "")]                      // 7 total digits -> fails
    [InlineData("+1", "2345678", true, "+12345678")]            // 8 total digits -> passes
    [InlineData("+1", "23456789012345", true, "+123456789012345")] // 15 total digits -> passes
    [InlineData("+1", "234567890123456", false, "")]            // 16 total digits -> fails
    public void TryNormalize_E164DigitLengthBoundaries_Enforces8To15Digits(
        string countryCode,
        string nationalNumber,
        bool expectedOk,
        string expectedNormalized)
    {
        var ok = PhoneNormalizer.TryNormalize(countryCode, nationalNumber, out var normalized, out var errorMessage);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedNormalized, normalized);
        if (expectedOk)
        {
            Assert.Null(errorMessage);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(errorMessage));
        }
    }

    [Fact]
    public void Normalize_ValidInput_ReturnsE164()
    {
        var result = PhoneNormalizer.Normalize("+20", "0100-123 4567");

        Assert.Equal("+201001234567", result);
    }

    [Fact]
    public void Normalize_InvalidInput_ThrowsDomainException400ValidationFailed()
    {
        var ex = Assert.Throws<DomainException>(() => PhoneNormalizer.Normalize("+33", "01001234567"));

        Assert.Equal(400, ex.Error.Status);
        Assert.Equal("validation-failed", ex.Error.Code);
    }

    [Theory]
    [InlineData("+201001234567", true)]
    [InlineData("+12345678", true)]
    [InlineData("+123456789012345", true)]
    [InlineData("201001234567", false)]
    [InlineData("+012345678", false)]
    [InlineData("+1234567", false)]
    [InlineData("+1234567890123456", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValidE164_ValidatesFormat(string? phone, bool expected)
    {
        Assert.Equal(expected, PhoneNormalizer.IsValidE164(phone));
    }

    [Fact]
    public void ToWhatsAppDigits_ValidE164_StripsLeadingPlus()
    {
        Assert.Equal("201001234567", PhoneNormalizer.ToWhatsAppDigits("+201001234567"));
    }

    [Theory]
    [InlineData("201001234567")]
    [InlineData("+123")]
    [InlineData("")]
    public void ToWhatsAppDigits_InvalidE164_ThrowsArgumentException(string invalid)
    {
        Assert.Throws<ArgumentException>(() => PhoneNormalizer.ToWhatsAppDigits(invalid));
    }

    [Fact]
    public void ExtractLast4_ValidE164_ReturnsLastFourDigits()
    {
        Assert.Equal("4567", PhoneNormalizer.ExtractLast4("+201001234567"));
    }

    [Theory]
    [InlineData("201001234567")]
    [InlineData("+123")]
    [InlineData("")]
    public void ExtractLast4_InvalidE164_ThrowsArgumentException(string invalid)
    {
        Assert.Throws<ArgumentException>(() => PhoneNormalizer.ExtractLast4(invalid));
    }
}
