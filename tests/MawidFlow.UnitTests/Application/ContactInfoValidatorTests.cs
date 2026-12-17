using MawidFlow.Application.Booking;
using Xunit;

namespace MawidFlow.UnitTests.Application;

public sealed class ContactInfoValidatorTests
{
    private readonly ContactInfoValidator _validator = new();

    private static ContactInfo ValidContact() => new(
        FullName: "أحمد محمد",
        PhoneCountryCode: "+20",
        PhoneNational: "01001234567",
        Email: "ahmed@example.com",
        PreferredLocale: "ar");

    [Fact]
    public void Validate_ValidArabicContactWithEmail_Passes()
    {
        var result = _validator.Validate(ValidContact());

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_ValidEnglishContactWithoutEmail_Passes()
    {
        var contact = new ContactInfo(
            FullName: "Sarah Ali",
            PhoneCountryCode: "+966",
            PhoneNational: "0501234567",
            Email: null,
            PreferredLocale: "en");

        var result = _validator.Validate(contact);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData(" A ")]
    [InlineData(" ")]
    [InlineData("")]
    public void Validate_FullNameTrimmedTooShort_Fails(string fullName)
    {
        var contact = ValidContact() with { FullName = fullName };

        var result = _validator.Validate(contact);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_FullNameTrimmedExceeds100Chars_Fails()
    {
        var contact = ValidContact() with { FullName = new string('a', 101) };

        var result = _validator.Validate(contact);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData(" Al ")]
    public void Validate_FullNameTrimmedAtMinBoundary_Passes(string fullName)
    {
        var contact = ValidContact() with { FullName = fullName };

        var result = _validator.Validate(contact);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_FullNameTrimmedAtMax100Boundary_Passes()
    {
        var contact = ValidContact() with { FullName = $"  {new string('a', 100)}  " };

        var result = _validator.Validate(contact);

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("+33", "612345678")]
    [InlineData("", "01001234567")]
    [InlineData("+20", "0")]
    [InlineData("+20", "٠١٠٠١٢٣٤٥٦٧")]
    [InlineData("+20", "100abc1234")]
    [InlineData("+20", "")]
    public void Validate_InvalidPhoneFields_Fails(string countryCode, string nationalNumber)
    {
        var contact = ValidContact() with
        {
            PhoneCountryCode = countryCode,
            PhoneNational = nationalNumber
        };

        var result = _validator.Validate(contact);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("user@")]
    [InlineData("@example.com")]
    [InlineData("a b@example.com")]
    public void Validate_InvalidEmailFormat_Fails(string email)
    {
        var contact = ValidContact() with { Email = email };

        var result = _validator.Validate(contact);

        Assert.False(result.IsValid);
    }

    [Fact]
    public void Validate_EmailExceeds254Chars_Fails()
    {
        var tooLongEmail = $"{new string('a', 243)}@example.com"; // 255 chars
        Assert.Equal(255, tooLongEmail.Length);

        var contact = ValidContact() with { Email = tooLongEmail };

        var result = _validator.Validate(contact);

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("fr")]
    [InlineData("AR")]
    [InlineData("EN")]
    [InlineData("")]
    public void Validate_UnsupportedPreferredLocale_Fails(string locale)
    {
        var contact = ValidContact() with { PreferredLocale = locale };

        var result = _validator.Validate(contact);

        Assert.False(result.IsValid);
    }
}
