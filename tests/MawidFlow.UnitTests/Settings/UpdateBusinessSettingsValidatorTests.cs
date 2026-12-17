using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Settings;

[Trait("Category", "CatalogAndSettings")]
public sealed class UpdateBusinessSettingsValidatorTests
{
    private readonly UpdateBusinessSettingsValidator _validator = new(new StubTimeZoneValidator());

    private static UpdateBusinessSettingsRequest CreateValidRequest() =>
        new(
            NameAr: "عيادة موعد فلو",
            NameEn: "MawidFlow Clinic",
            LogoUrl: "https://cdn.example.com/logo.png",
            PrimaryColor: "#0F766E",
            TimeZoneId: "Africa/Cairo",
            DefaultLocale: "ar",
            Currency: "EGP",
            WhatsAppNumber: "+201001234567",
            CancellationCutoffHours: 12,
            TerminologyPreset: TerminologyPreset.DoctorPatient,
            RowVersion: 1u);

    [Fact]
    public void Validate_ValidPayload_Passes()
    {
        var result = _validator.Validate(CreateValidRequest());

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_NullLogoUrl_Passes()
    {
        var result = _validator.Validate(CreateValidRequest() with { LogoUrl = null });

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("أ")]
    [InlineData("   ")]
    public void Validate_NameArTooShort_ReturnsLength2To100(string nameAr)
    {
        var result = _validator.Validate(CreateValidRequest() with { NameAr = nameAr });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "NameAr");
        Assert.Equal("LENGTH_2_100", error.ErrorMessage);
    }

    [Fact]
    public void Validate_NameArTooLong_ReturnsLength2To100()
    {
        var result = _validator.Validate(CreateValidRequest() with { NameAr = new string('أ', 101) });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "NameAr");
        Assert.Equal("LENGTH_2_100", error.ErrorMessage);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("   ")]
    public void Validate_NameEnTooShort_ReturnsLength2To100(string nameEn)
    {
        var result = _validator.Validate(CreateValidRequest() with { NameEn = nameEn });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "NameEn");
        Assert.Equal("LENGTH_2_100", error.ErrorMessage);
    }

    [Fact]
    public void Validate_NameEnTooLong_ReturnsLength2To100()
    {
        var result = _validator.Validate(CreateValidRequest() with { NameEn = new string('A', 101) });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "NameEn");
        Assert.Equal("LENGTH_2_100", error.ErrorMessage);
    }

    [Theory]
    [InlineData("http://example.com/logo.png")]
    [InlineData("/images/logo.png")]
    [InlineData("not-a-url")]
    public void Validate_LogoUrlInvalid_ReturnsLogoUrlInvalid(string logoUrl)
    {
        var result = _validator.Validate(CreateValidRequest() with { LogoUrl = logoUrl });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "LogoUrl");
        Assert.Equal("LOGO_URL_INVALID", error.ErrorMessage);
    }

    [Fact]
    public void Validate_LogoUrlOver500Chars_ReturnsLengthMax500()
    {
        var longUrl = "https://example.com/" + new string('a', 481);
        Assert.Equal(501, longUrl.Length);

        var result = _validator.Validate(CreateValidRequest() with { LogoUrl = longUrl });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "LogoUrl");
        Assert.Equal("LENGTH_MAX_500", error.ErrorMessage);
    }

    [Theory]
    [InlineData("0F766E")]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    public void Validate_PrimaryColorInvalidHex_ReturnsColorHexInvalid(string color)
    {
        var result = _validator.Validate(CreateValidRequest() with { PrimaryColor = color });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "PrimaryColor");
        Assert.Equal("COLOR_HEX_INVALID", error.ErrorMessage);
    }

    [Fact]
    public void Validate_PrimaryColorLowContrast777777_ReturnsColorContrastLow()
    {
        var result = _validator.Validate(CreateValidRequest() with { PrimaryColor = "#777777" });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "PrimaryColor");
        Assert.Equal("COLOR_CONTRAST_LOW", error.ErrorMessage);
    }

    [Fact]
    public void Validate_PrimaryColorBoundary767676_Passes()
    {
        var result = _validator.Validate(CreateValidRequest() with { PrimaryColor = "#767676" });

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_InvalidTimeZone_ReturnsTimezoneInvalid()
    {
        var result = _validator.Validate(CreateValidRequest() with { TimeZoneId = "Mars/Olympus" });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "TimeZoneId");
        Assert.Equal("TIMEZONE_INVALID", error.ErrorMessage);
    }

    [Fact]
    public void Validate_InvalidLocale_ReturnsLocaleInvalid()
    {
        var result = _validator.Validate(CreateValidRequest() with { DefaultLocale = "fr" });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "DefaultLocale");
        Assert.Equal("LOCALE_INVALID", error.ErrorMessage);
    }

    [Theory]
    [InlineData("egp")]
    [InlineData("US")]
    [InlineData("USDD")]
    public void Validate_InvalidCurrency_ReturnsCurrencyInvalid(string currency)
    {
        var result = _validator.Validate(CreateValidRequest() with { Currency = currency });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "Currency");
        Assert.Equal("CURRENCY_INVALID", error.ErrorMessage);
    }

    [Theory]
    [InlineData("01001234567")]
    [InlineData("+0123456789")]
    [InlineData("+20123")]
    public void Validate_InvalidWhatsAppNumber_ReturnsWhatsAppNumberInvalid(string phone)
    {
        var result = _validator.Validate(CreateValidRequest() with { WhatsAppNumber = phone });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "WhatsAppNumber");
        Assert.Equal("WHATSAPP_NUMBER_INVALID", error.ErrorMessage);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(169)]
    public void Validate_InvalidCancellationCutoff_ReturnsRange0To168(int hours)
    {
        var result = _validator.Validate(CreateValidRequest() with { CancellationCutoffHours = hours });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "CancellationCutoffHours");
        Assert.Equal("RANGE_0_168", error.ErrorMessage);
    }

    [Fact]
    public void Validate_UndefinedTerminologyPreset_ReturnsTerminologyPresetInvalid()
    {
        var result = _validator.Validate(CreateValidRequest() with { TerminologyPreset = (TerminologyPreset)999 });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "TerminologyPreset");
        Assert.Equal("TERMINOLOGY_PRESET_INVALID", error.ErrorMessage);
    }

    [Fact]
    public void Validate_ZeroRowVersion_ReturnsRequired()
    {
        var result = _validator.Validate(CreateValidRequest() with { RowVersion = 0u });

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "RowVersion");
        Assert.Equal("REQUIRED", error.ErrorMessage);
    }

    private sealed class StubTimeZoneValidator : ITimeZoneValidator
    {
        public bool IsValidIanaTimeZone(string timeZoneId) =>
            timeZoneId is "Africa/Cairo" or "UTC" or "Asia/Riyadh";

        public TimeZoneInfo ResolveOrThrow(string timeZoneId) => TimeZoneInfo.Utc;
    }
}
