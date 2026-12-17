using MawidFlow.Application.Identity;
using Xunit;

namespace MawidFlow.UnitTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class LoginValidatorTests
{
    private readonly LoginValidator _validator = new();

    [Fact]
    public void Validate_AcceptsWellFormedCredentials()
    {
        var result = _validator.Validate(new LoginRequest("admin@clinic.test", "Passw0rd!"));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void Validate_RejectsEmptyEmail()
    {
        var result = _validator.Validate(new LoginRequest(string.Empty, "Passw0rd!"));

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "Email");
        Assert.Equal("REQUIRED", error.ErrorMessage);
    }

    [Fact]
    public void Validate_RejectsMalformedEmail()
    {
        var result = _validator.Validate(new LoginRequest("not-an-email", "Passw0rd!"));

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "Email");
        Assert.Equal("EMAIL_INVALID", error.ErrorMessage);
    }

    [Fact]
    public void Validate_RejectsEmailOver256Chars()
    {
        var tooLongEmail = $"{new string('a', 245)}@clinic.test"; // 245 + 12 = 257 chars
        Assert.Equal(257, tooLongEmail.Length);

        var result = _validator.Validate(new LoginRequest(tooLongEmail, "Passw0rd!"));

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "Email");
        Assert.Equal("LENGTH_MAX_256", error.ErrorMessage);
    }

    [Fact]
    public void Validate_RejectsEmptyPassword()
    {
        var result = _validator.Validate(new LoginRequest("admin@clinic.test", string.Empty));

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "Password");
        Assert.Equal("REQUIRED", error.ErrorMessage);
    }

    [Fact]
    public void Validate_RejectsPasswordOver128Chars()
    {
        var tooLongPassword = new string('a', 129);

        var result = _validator.Validate(new LoginRequest("admin@clinic.test", tooLongPassword));

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == "Password");
        Assert.Equal("LENGTH_MAX_128", error.ErrorMessage);
    }
}
