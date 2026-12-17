using MawidFlow.Application.Catalog;
using Xunit;

namespace MawidFlow.UnitTests.Catalog;

[Trait("Category", "CatalogAndSettings")]
public sealed class CatalogValidatorsTests
{
    private readonly CreateServiceValidator _createValidator = new();
    private readonly UpdateServiceValidator _updateValidator = new();
    private readonly CreateProviderValidator _createProviderValidator = new();
    private readonly UpdateProviderValidator _updateProviderValidator = new();
    private readonly ReplaceProviderServicesValidator _replaceProviderServicesValidator = new();
    private readonly BlockedSlotValidator _blockedSlotValidator = new();

    private static CreateServiceRequest CreateValidCreateRequest() =>
        new(
            NameAr: "كشف عام",
            NameEn: "General Consultation",
            DescriptionAr: "فحص طبي عام مع الطبيب المختص",
            DescriptionEn: "General medical consultation with a specialist",
            DurationMinutes: 30,
            BufferMinutes: 10,
            Price: 350.00m,
            IsActive: true,
            DisplayOrder: 1);

    private static UpdateServiceRequest CreateValidUpdateRequest() =>
        new(
            NameAr: "كشف عام",
            NameEn: "General Consultation",
            DescriptionAr: "فحص طبي عام مع الطبيب المختص",
            DescriptionEn: "General medical consultation with a specialist",
            DurationMinutes: 30,
            BufferMinutes: 10,
            Price: 350.00m,
            IsActive: true,
            DisplayOrder: 1);

    [Fact]
    public void CreateValidator_ValidRequest_Passes()
    {
        var result = _createValidator.Validate(CreateValidCreateRequest());

        Assert.True(result.IsValid);
    }

    [Fact]
    public void UpdateValidator_ValidRequest_Passes()
    {
        var result = _updateValidator.Validate(CreateValidUpdateRequest());

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("أ")]
    [InlineData("  أ  ")]
    public void Validators_NameArTooShortAfterTrim_ReturnLength2To100(string nameAr)
    {
        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { NameAr = nameAr });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { NameAr = nameAr });

        AssertSingleError(createResult, "NameAr", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameAr", "LENGTH_2_100");
    }

    [Fact]
    public void Validators_NameArOver100AfterTrim_ReturnLength2To100()
    {
        var tooLong = new string('أ', 101);

        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { NameAr = tooLong });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { NameAr = tooLong });

        AssertSingleError(createResult, "NameAr", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameAr", "LENGTH_2_100");
    }

    [Fact]
    public void Validators_NameAr100CharsWithPaddingSpaces_Pass()
    {
        var exactWithSpaces = "  " + new string('أ', 100) + "  ";

        Assert.True(_createValidator.Validate(CreateValidCreateRequest() with { NameAr = exactWithSpaces }).IsValid);
        Assert.True(_updateValidator.Validate(CreateValidUpdateRequest() with { NameAr = exactWithSpaces }).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("  A  ")]
    public void Validators_NameEnTooShortAfterTrim_ReturnLength2To100(string nameEn)
    {
        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { NameEn = nameEn });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { NameEn = nameEn });

        AssertSingleError(createResult, "NameEn", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameEn", "LENGTH_2_100");
    }

    [Fact]
    public void Validators_NameEnOver100AfterTrim_ReturnLength2To100()
    {
        var tooLong = new string('A', 101);

        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { NameEn = tooLong });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { NameEn = tooLong });

        AssertSingleError(createResult, "NameEn", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameEn", "LENGTH_2_100");
    }

    [Fact]
    public void Validators_DescriptionArOver500_ReturnLengthMax500()
    {
        var tooLong = new string('ب', 501);

        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { DescriptionAr = tooLong });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { DescriptionAr = tooLong });

        AssertSingleError(createResult, "DescriptionAr", "LENGTH_MAX_500");
        AssertSingleError(updateResult, "DescriptionAr", "LENGTH_MAX_500");
    }

    [Fact]
    public void Validators_DescriptionEnOver500_ReturnLengthMax500()
    {
        var tooLong = new string('B', 501);

        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { DescriptionEn = tooLong });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { DescriptionEn = tooLong });

        AssertSingleError(createResult, "DescriptionEn", "LENGTH_MAX_500");
        AssertSingleError(updateResult, "DescriptionEn", "LENGTH_MAX_500");
    }

    [Fact]
    public void Validators_NullAnd500CharDescriptions_Pass()
    {
        var exact500 = new string('x', 500);

        Assert.True(_createValidator.Validate(CreateValidCreateRequest() with
        {
            DescriptionAr = null,
            DescriptionEn = exact500
        }).IsValid);

        Assert.True(_updateValidator.Validate(CreateValidUpdateRequest() with
        {
            DescriptionAr = "   ",
            DescriptionEn = exact500
        }).IsValid);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(481)]
    public void Validators_DurationMinutesOutOfRange_ReturnRange5To480(int duration)
    {
        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { DurationMinutes = duration });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { DurationMinutes = duration });

        AssertSingleError(createResult, "DurationMinutes", "RANGE_5_480");
        AssertSingleError(updateResult, "DurationMinutes", "RANGE_5_480");
    }

    [Theory]
    [InlineData(5)]
    [InlineData(480)]
    public void Validators_DurationMinutesBoundaries_Pass(int duration)
    {
        Assert.True(_createValidator.Validate(CreateValidCreateRequest() with { DurationMinutes = duration }).IsValid);
        Assert.True(_updateValidator.Validate(CreateValidUpdateRequest() with { DurationMinutes = duration }).IsValid);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(121)]
    public void Validators_BufferMinutesOutOfRange_ReturnRange0To120(int buffer)
    {
        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { BufferMinutes = buffer });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { BufferMinutes = buffer });

        AssertSingleError(createResult, "BufferMinutes", "RANGE_0_120");
        AssertSingleError(updateResult, "BufferMinutes", "RANGE_0_120");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(120)]
    public void Validators_BufferMinutesBoundaries_Pass(int buffer)
    {
        Assert.True(_createValidator.Validate(CreateValidCreateRequest() with { BufferMinutes = buffer }).IsValid);
        Assert.True(_updateValidator.Validate(CreateValidUpdateRequest() with { BufferMinutes = buffer }).IsValid);
    }

    [Theory]
    [InlineData(-0.01)]
    [InlineData(100000000.00)]
    public void Validators_PriceOutOfRange_ReturnPriceInvalid(decimal price)
    {
        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { Price = price });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { Price = price });

        AssertSingleError(createResult, "Price", "PRICE_INVALID");
        AssertSingleError(updateResult, "Price", "PRICE_INVALID");
    }

    [Fact]
    public void Validators_PriceMoreThan2DecimalPlaces_ReturnPriceScaleMax2()
    {
        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { Price = 10.123m });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { Price = 10.123m });

        AssertSingleError(createResult, "Price", "PRICE_SCALE_MAX_2");
        AssertSingleError(updateResult, "Price", "PRICE_SCALE_MAX_2");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99999999.99)]
    public void Validators_PriceBoundaries_Pass(decimal price)
    {
        Assert.True(_createValidator.Validate(CreateValidCreateRequest() with { Price = price }).IsValid);
        Assert.True(_updateValidator.Validate(CreateValidUpdateRequest() with { Price = price }).IsValid);
    }

    [Fact]
    public void Validators_DisplayOrderNegative_ReturnMin0()
    {
        var createResult = _createValidator.Validate(CreateValidCreateRequest() with { DisplayOrder = -1 });
        var updateResult = _updateValidator.Validate(CreateValidUpdateRequest() with { DisplayOrder = -1 });

        AssertSingleError(createResult, "DisplayOrder", "MIN_0");
        AssertSingleError(updateResult, "DisplayOrder", "MIN_0");
    }

    [Fact]
    public void Validators_DisplayOrderZero_Passes()
    {
        Assert.True(_createValidator.Validate(CreateValidCreateRequest() with { DisplayOrder = 0 }).IsValid);
        Assert.True(_updateValidator.Validate(CreateValidUpdateRequest() with { DisplayOrder = 0 }).IsValid);
    }

    private static CreateProviderRequest CreateValidCreateProviderRequest() =>
        new(
            NameAr: "د. سارة محمود",
            NameEn: "Dr. Sara Mahmoud",
            SpecialtyAr: "طب عام",
            SpecialtyEn: "General Medicine",
            IsActive: true,
            DisplayOrder: 1,
            UserId: null);

    private static UpdateProviderRequest CreateValidUpdateProviderRequest() =>
        new(
            NameAr: "د. سارة محمود",
            NameEn: "Dr. Sara Mahmoud",
            SpecialtyAr: "طب عام",
            SpecialtyEn: "General Medicine",
            IsActive: true,
            DisplayOrder: 1,
            UserId: null);

    [Fact]
    public void ProviderValidators_ValidRequests_Pass()
    {
        Assert.True(_createProviderValidator.Validate(CreateValidCreateProviderRequest()).IsValid);
        Assert.True(_updateProviderValidator.Validate(CreateValidUpdateProviderRequest()).IsValid);
        Assert.True(_createProviderValidator.Validate(CreateValidCreateProviderRequest() with { UserId = Guid.CreateVersion7() }).IsValid);
        Assert.True(_updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { UserId = Guid.CreateVersion7() }).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("د")]
    [InlineData("  د  ")]
    public void ProviderValidators_NameArTooShortAfterTrim_ReturnLength2To100(string nameAr)
    {
        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { NameAr = nameAr });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { NameAr = nameAr });

        AssertSingleError(createResult, "NameAr", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameAr", "LENGTH_2_100");
    }

    [Fact]
    public void ProviderValidators_NameArOver100AfterTrim_ReturnLength2To100()
    {
        var tooLong = new string('أ', 101);

        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { NameAr = tooLong });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { NameAr = tooLong });

        AssertSingleError(createResult, "NameAr", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameAr", "LENGTH_2_100");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("  A  ")]
    public void ProviderValidators_NameEnTooShortAfterTrim_ReturnLength2To100(string nameEn)
    {
        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { NameEn = nameEn });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { NameEn = nameEn });

        AssertSingleError(createResult, "NameEn", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameEn", "LENGTH_2_100");
    }

    [Fact]
    public void ProviderValidators_NameEnOver100AfterTrim_ReturnLength2To100()
    {
        var tooLong = new string('A', 101);

        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { NameEn = tooLong });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { NameEn = tooLong });

        AssertSingleError(createResult, "NameEn", "LENGTH_2_100");
        AssertSingleError(updateResult, "NameEn", "LENGTH_2_100");
    }

    [Fact]
    public void ProviderValidators_SpecialtyArOver100_ReturnLengthMax100()
    {
        var tooLong = new string('ت', 101);

        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { SpecialtyAr = tooLong });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { SpecialtyAr = tooLong });

        AssertSingleError(createResult, "SpecialtyAr", "LENGTH_MAX_100");
        AssertSingleError(updateResult, "SpecialtyAr", "LENGTH_MAX_100");
    }

    [Fact]
    public void ProviderValidators_SpecialtyEnOver100_ReturnLengthMax100()
    {
        var tooLong = new string('S', 101);

        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { SpecialtyEn = tooLong });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { SpecialtyEn = tooLong });

        AssertSingleError(createResult, "SpecialtyEn", "LENGTH_MAX_100");
        AssertSingleError(updateResult, "SpecialtyEn", "LENGTH_MAX_100");
    }

    [Fact]
    public void ProviderValidators_NullWhitespaceAnd100CharSpecialties_Pass()
    {
        var exact100 = new string('x', 100);

        Assert.True(_createProviderValidator.Validate(CreateValidCreateProviderRequest() with
        {
            SpecialtyAr = null,
            SpecialtyEn = exact100
        }).IsValid);

        Assert.True(_updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with
        {
            SpecialtyAr = "   ",
            SpecialtyEn = "  " + exact100 + "  "
        }).IsValid);
    }

    [Fact]
    public void ProviderValidators_DisplayOrderNegative_ReturnMin0()
    {
        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { DisplayOrder = -1 });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { DisplayOrder = -1 });

        AssertSingleError(createResult, "DisplayOrder", "MIN_0");
        AssertSingleError(updateResult, "DisplayOrder", "MIN_0");
    }

    [Fact]
    public void ProviderValidators_UserIdEmptyGuid_ReturnUuidInvalid()
    {
        var createResult = _createProviderValidator.Validate(CreateValidCreateProviderRequest() with { UserId = Guid.Empty });
        var updateResult = _updateProviderValidator.Validate(CreateValidUpdateProviderRequest() with { UserId = Guid.Empty });

        AssertSingleError(createResult, "UserId", "UUID_INVALID");
        AssertSingleError(updateResult, "UserId", "UUID_INVALID");
    }

    [Fact]
    public void ReplaceProviderServicesValidator_NullServiceIds_ReturnsRequired()
    {
        var result = _replaceProviderServicesValidator.Validate(new ReplaceProviderServicesRequest(null!));

        AssertSingleError(result, "ServiceIds", "REQUIRED");
    }

    [Fact]
    public void ReplaceProviderServicesValidator_EmptyGuidElement_ReturnsUuidInvalid()
    {
        var result = _replaceProviderServicesValidator.Validate(
            new ReplaceProviderServicesRequest([Guid.CreateVersion7(), Guid.Empty]));

        AssertSingleError(result, "ServiceIds", "UUID_INVALID");
    }

    [Fact]
    public void ReplaceProviderServicesValidator_EmptyListAndValidIds_Pass()
    {
        Assert.True(_replaceProviderServicesValidator.Validate(new ReplaceProviderServicesRequest([])).IsValid);
        Assert.True(_replaceProviderServicesValidator.Validate(new ReplaceProviderServicesRequest([Guid.CreateVersion7()])).IsValid);
    }

    private static CreateBlockedSlotRequest CreateValidBlockedSlotRequest() =>
        new(
            ProviderId: null,
            StartLocal: "2026-12-20T10:00",
            EndLocal: "2026-12-20T12:00",
            Reason: "Clinic maintenance");

    [Fact]
    public void BlockedSlotValidator_ValidRequest_Passes()
    {
        Assert.True(_blockedSlotValidator.Validate(CreateValidBlockedSlotRequest()).IsValid);
        Assert.True(_blockedSlotValidator.Validate(CreateValidBlockedSlotRequest() with
        {
            ProviderId = Guid.CreateVersion7(),
            Reason = new string('R', 200)
        }).IsValid);
    }

    [Theory]
    [InlineData("2026-12-20 10:00")]
    [InlineData("2026-12-20T10:00:00Z")]
    [InlineData("")]
    public void BlockedSlotValidator_MalformedStartLocal_ReturnsDateTimeLocalInvalid(string startLocal)
    {
        var result = _blockedSlotValidator.Validate(CreateValidBlockedSlotRequest() with { StartLocal = startLocal });

        AssertSingleError(result, "StartLocal", "DATETIME_LOCAL_INVALID");
    }

    [Theory]
    [InlineData("2026-12-20 12:00")]
    [InlineData("2026-12-20T12:00:00Z")]
    [InlineData("")]
    public void BlockedSlotValidator_MalformedEndLocal_ReturnsDateTimeLocalInvalid(string endLocal)
    {
        var result = _blockedSlotValidator.Validate(CreateValidBlockedSlotRequest() with { EndLocal = endLocal });

        AssertSingleError(result, "EndLocal", "DATETIME_LOCAL_INVALID");
    }

    [Theory]
    [InlineData("2026-12-20T10:00", "2026-12-20T10:00")]
    [InlineData("2026-12-20T12:00", "2026-12-20T10:00")]
    public void BlockedSlotValidator_EndLocalBeforeOrEqualStartLocal_ReturnsEndBeforeStart(
        string startLocal,
        string endLocal)
    {
        var result = _blockedSlotValidator.Validate(CreateValidBlockedSlotRequest() with
        {
            StartLocal = startLocal,
            EndLocal = endLocal
        });

        AssertSingleError(result, "EndLocal", "END_BEFORE_START");
    }

    [Fact]
    public void BlockedSlotValidator_ReasonOver200Chars_ReturnsLengthMax200()
    {
        var result = _blockedSlotValidator.Validate(CreateValidBlockedSlotRequest() with
        {
            Reason = new string('R', 201)
        });

        AssertSingleError(result, "Reason", "LENGTH_MAX_200");
    }

    [Fact]
    public void BlockedSlotValidator_ProviderIdEmptyGuid_ReturnsUuidInvalid()
    {
        var result = _blockedSlotValidator.Validate(CreateValidBlockedSlotRequest() with
        {
            ProviderId = Guid.Empty
        });

        AssertSingleError(result, "ProviderId", "UUID_INVALID");
    }

    private static void AssertSingleError(
        FluentValidation.Results.ValidationResult result,
        string propertyName,
        string expectedMessage)
    {
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == propertyName);
        Assert.Equal(expectedMessage, error.ErrorMessage);
    }
}
