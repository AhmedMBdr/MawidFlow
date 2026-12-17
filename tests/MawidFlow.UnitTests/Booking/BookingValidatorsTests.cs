using FluentValidation.Results;
using MawidFlow.Application.Booking;
using Xunit;

namespace MawidFlow.UnitTests.Booking;

public sealed class BookingValidatorsTests
{
    private readonly CreatePublicBookingValidator _createValidator = new();
    private readonly LookupPublicBookingValidator _lookupValidator = new();
    private readonly CancelPublicBookingValidator _cancelValidator = new();

    private static CreatePublicBookingRequest ValidCreateRequest() =>
        new(
            ServiceId: Guid.CreateVersion7(),
            ProviderId: Guid.CreateVersion7(),
            StartUtc: new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
            FullName: "أحمد محمد",
            PhoneCountryCode: "+20",
            PhoneNational: "01001234567",
            Email: "ahmed@example.com",
            PreferredLocale: "ar");

    [Fact]
    public void CreateValidator_ValidRequest_Passes()
    {
        var result = _createValidator.Validate(ValidCreateRequest());
        Assert.True(result.IsValid);
    }

    [Fact]
    public void CreateValidator_NullOrEmptyOptionalEmail_Passes()
    {
        Assert.True(_createValidator.Validate(ValidCreateRequest() with { Email = null }).IsValid);
        Assert.True(_createValidator.Validate(ValidCreateRequest() with { Email = string.Empty }).IsValid);
    }

    [Fact]
    public void CreateValidator_EmptyServiceId_ReturnsUuidInvalid()
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { ServiceId = Guid.Empty });
        AssertSingleError(result, "ServiceId", "UUID_INVALID");
    }

    [Fact]
    public void CreateValidator_EmptyProviderId_ReturnsUuidInvalid()
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { ProviderId = Guid.Empty });
        AssertSingleError(result, "ProviderId", "UUID_INVALID");
    }

    [Fact]
    public void CreateValidator_DefaultStartUtc_ReturnsRequired()
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { StartUtc = default });
        AssertSingleError(result, "StartUtc", "REQUIRED");
    }

    [Fact]
    public void CreateValidator_UnspecifiedKindNonDefaultStartUtc_PassesValidator()
    {
        var unspecified = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Unspecified);
        var result = _createValidator.Validate(ValidCreateRequest() with { StartUtc = unspecified });
        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("  A  ")]
    public void CreateValidator_FullNameTooShortAfterTrim_ReturnsLength2To100(string fullName)
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { FullName = fullName });
        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Fact]
    public void CreateValidator_FullNameOver100AfterTrim_ReturnsLength2To100()
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { FullName = new string('a', 101) });
        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Fact]
    public void CreateValidator_FullNameBoundariesAfterTrim_Pass()
    {
        Assert.True(_createValidator.Validate(ValidCreateRequest() with { FullName = "  Al  " }).IsValid);
        Assert.True(_createValidator.Validate(ValidCreateRequest() with { FullName = $"  {new string('a', 100)}  " }).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("+33")]
    [InlineData("+999")]
    public void CreateValidator_InvalidCountryCode_ReturnsCountryCodeInvalid(string countryCode)
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { PhoneCountryCode = countryCode });
        AssertSingleError(result, "PhoneCountryCode", "COUNTRY_CODE_INVALID");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("٠١٠٠١٢٣٤٥٦٧")]
    [InlineData("100abc1234")]
    [InlineData("123")]
    public void CreateValidator_InvalidPhoneNational_ReturnsPhoneInvalid(string phoneNational)
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { PhoneNational = phoneNational });
        AssertSingleError(result, "PhoneNational", "PHONE_INVALID");
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("user@")]
    [InlineData("@example.com")]
    [InlineData("a b@example.com")]
    [InlineData("   ")]
    public void CreateValidator_InvalidEmail_ReturnsEmailInvalid(string email)
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { Email = email });
        AssertSingleError(result, "Email", "EMAIL_INVALID");
    }

    [Fact]
    public void CreateValidator_EmailExceeds254_ReturnsLengthMax254()
    {
        var tooLongEmail = $"{new string('a', 243)}@example.com";
        Assert.Equal(255, tooLongEmail.Length);

        var result = _createValidator.Validate(ValidCreateRequest() with { Email = tooLongEmail });
        AssertSingleError(result, "Email", "LENGTH_MAX_254");
    }

    [Theory]
    [InlineData("")]
    [InlineData("fr")]
    [InlineData("AR")]
    [InlineData("EN")]
    public void CreateValidator_InvalidLocale_ReturnsLocaleInvalid(string locale)
    {
        var result = _createValidator.Validate(ValidCreateRequest() with { PreferredLocale = locale });
        AssertSingleError(result, "PreferredLocale", "LOCALE_INVALID");
    }

    [Fact]
    public void LookupValidator_ValidRequest_Passes()
    {
        Assert.True(_lookupValidator.Validate(new LookupPublicBookingRequest("MWF-2026-0001", "4567")).IsValid);
        Assert.True(_lookupValidator.Validate(new LookupPublicBookingRequest(new string('A', 32), "0000")).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void LookupValidator_EmptyReferenceCode_ReturnsRequired(string referenceCode)
    {
        var result = _lookupValidator.Validate(new LookupPublicBookingRequest(referenceCode, "4567"));
        AssertSingleError(result, "ReferenceCode", "REQUIRED");
    }

    [Fact]
    public void LookupValidator_ReferenceCodeOver32_ReturnsLengthMax32()
    {
        var result = _lookupValidator.Validate(new LookupPublicBookingRequest(new string('A', 33), "4567"));
        AssertSingleError(result, "ReferenceCode", "LENGTH_MAX_32");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void LookupValidator_EmptyPhoneLast4_ReturnsRequired(string phoneLast4)
    {
        var result = _lookupValidator.Validate(new LookupPublicBookingRequest("MWF-2026-0001", phoneLast4));
        AssertSingleError(result, "PhoneLast4", "REQUIRED");
    }

    [Theory]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("12a4")]
    [InlineData("١٢٣٤")]
    public void LookupValidator_NonFourDigitPhoneLast4_ReturnsPhoneLast4Invalid(string phoneLast4)
    {
        var result = _lookupValidator.Validate(new LookupPublicBookingRequest("MWF-2026-0001", phoneLast4));
        AssertSingleError(result, "PhoneLast4", "PHONE_LAST4_INVALID");
    }

    [Fact]
    public void CancelValidator_ValidRequests_Pass()
    {
        Assert.True(_cancelValidator.Validate(new CancelPublicBookingRequest("4567", null)).IsValid);
        Assert.True(_cancelValidator.Validate(new CancelPublicBookingRequest("4567", new string('R', 500))).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void CancelValidator_EmptyPhoneLast4_ReturnsRequired(string phoneLast4)
    {
        var result = _cancelValidator.Validate(new CancelPublicBookingRequest(phoneLast4, null));
        AssertSingleError(result, "PhoneLast4", "REQUIRED");
    }

    [Theory]
    [InlineData("123")]
    [InlineData("12345")]
    [InlineData("12a4")]
    [InlineData("١٢٣٤")]
    public void CancelValidator_NonFourDigitPhoneLast4_ReturnsPhoneLast4Invalid(string phoneLast4)
    {
        var result = _cancelValidator.Validate(new CancelPublicBookingRequest(phoneLast4, null));
        AssertSingleError(result, "PhoneLast4", "PHONE_LAST4_INVALID");
    }

    [Fact]
    public void CancelValidator_ReasonOver500_ReturnsLengthMax500()
    {
        var result = _cancelValidator.Validate(new CancelPublicBookingRequest("4567", new string('R', 501)));
        AssertSingleError(result, "Reason", "LENGTH_MAX_500");
    }

    private static void AssertSingleError(ValidationResult result, string propertyName, string expectedMessage)
    {
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == propertyName);
        Assert.Equal(expectedMessage, error.ErrorMessage);
    }
}
