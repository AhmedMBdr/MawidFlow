using FluentValidation.Results;
using MawidFlow.Application.Identity;
using Xunit;

namespace MawidFlow.UnitTests.Identity;

[Trait("Category", "CatalogAndSettings")]
public sealed class StaffUserValidatorsTests
{
    private readonly CreateStaffUserValidator _createValidator = new();
    private readonly UpdateStaffUserValidator _updateValidator = new();
    private readonly ResetStaffPasswordValidator _resetPasswordValidator = new();

    private static CreateStaffUserRequest CreateValidCreateRequest(
        string email = "reception@clinic.test",
        string fullName = "Sara Mansour",
        string role = StaffRoles.Receptionist,
        string password = "Passw0rd!123",
        bool isActive = true) =>
        new(email, fullName, role, password, isActive);

    private static UpdateStaffUserRequest CreateValidUpdateRequest(
        string fullName = "Sara Mansour",
        string role = StaffRoles.Receptionist,
        bool isActive = true,
        string? email = null) =>
        new(fullName, role, isActive, email);

    [Theory]
    [InlineData(StaffRoles.Admin)]
    [InlineData(StaffRoles.Receptionist)]
    [InlineData(StaffRoles.Provider)]
    public void CreateValidator_ValidRequest_Passes(string role)
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(role: role));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void CreateValidator_EmptyEmail_ReturnsRequired()
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(email: string.Empty));

        AssertSingleError(result, "Email", "REQUIRED");
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("missing-at.test")]
    public void CreateValidator_InvalidEmail_ReturnsEmailInvalid(string email)
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(email: email));

        AssertSingleError(result, "Email", "EMAIL_INVALID");
    }

    [Fact]
    public void CreateValidator_EmailOver256Chars_ReturnsLengthMax256()
    {
        var tooLongEmail = $"{new string('a', 245)}@clinic.test";
        Assert.Equal(257, tooLongEmail.Length);

        var result = _createValidator.Validate(CreateValidCreateRequest(email: tooLongEmail));

        AssertSingleError(result, "Email", "LENGTH_MAX_256");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("  A  ")]
    public void CreateValidator_FullNameTooShort_ReturnsLength2To100(string fullName)
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(fullName: fullName));

        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Fact]
    public void CreateValidator_FullNameOver100Chars_ReturnsLength2To100()
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(fullName: new string('A', 101)));

        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Theory]
    [InlineData("")]
    [InlineData("SuperAdmin")]
    [InlineData("admin")]
    [InlineData("Doctor")]
    public void CreateValidator_InvalidRole_ReturnsRoleInvalid(string role)
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(role: role));

        AssertSingleError(result, "Role", "ROLE_INVALID");
    }

    [Fact]
    public void CreateValidator_EmptyPassword_ReturnsRequired()
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(password: string.Empty));

        AssertSingleError(result, "Password", "REQUIRED");
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("short")]
    public void CreateValidator_PasswordUnder8Chars_ReturnsLength8To128(string password)
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(password: password));

        AssertSingleError(result, "Password", "LENGTH_8_128");
    }

    [Fact]
    public void CreateValidator_PasswordOver128Chars_ReturnsLength8To128()
    {
        var result = _createValidator.Validate(CreateValidCreateRequest(password: new string('p', 129)));

        AssertSingleError(result, "Password", "LENGTH_8_128");
    }

    [Fact]
    public void UpdateValidator_ValidRequestWithoutEmail_Passes()
    {
        var result = _updateValidator.Validate(CreateValidUpdateRequest(email: null));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void UpdateValidator_ValidRequestWithEmail_Passes()
    {
        var result = _updateValidator.Validate(CreateValidUpdateRequest(email: "new.email@clinic.test"));

        Assert.True(result.IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not-an-email")]
    public void UpdateValidator_NonNullInvalidEmail_ReturnsEmailInvalid(string email)
    {
        var result = _updateValidator.Validate(CreateValidUpdateRequest(email: email));

        AssertSingleError(result, "Email", "EMAIL_INVALID");
    }

    [Fact]
    public void UpdateValidator_NonNullEmailOver256Chars_ReturnsLengthMax256()
    {
        var tooLongEmail = $"{new string('a', 245)}@clinic.test";

        var result = _updateValidator.Validate(CreateValidUpdateRequest(email: tooLongEmail));

        AssertSingleError(result, "Email", "LENGTH_MAX_256");
    }

    [Theory]
    [InlineData("")]
    [InlineData("SuperAdmin")]
    [InlineData("receptionist")]
    public void UpdateValidator_InvalidRole_ReturnsRoleInvalid(string role)
    {
        var result = _updateValidator.Validate(CreateValidUpdateRequest(role: role));

        AssertSingleError(result, "Role", "ROLE_INVALID");
    }

    [Theory]
    [InlineData("")]
    [InlineData("A")]
    [InlineData("  A  ")]
    public void UpdateValidator_FullNameTooShort_ReturnsLength2To100(string fullName)
    {
        var result = _updateValidator.Validate(CreateValidUpdateRequest(fullName: fullName));

        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Fact]
    public void UpdateValidator_FullNameOver100Chars_ReturnsLength2To100()
    {
        var result = _updateValidator.Validate(CreateValidUpdateRequest(fullName: new string('A', 101)));

        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Fact]
    public void ResetPasswordValidator_ValidPassword_Passes()
    {
        var result = _resetPasswordValidator.Validate(new ResetStaffPasswordRequest("NewPassw0rd!"));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ResetPasswordValidator_EmptyPassword_ReturnsRequired()
    {
        var result = _resetPasswordValidator.Validate(new ResetStaffPasswordRequest(string.Empty));

        AssertSingleError(result, "Password", "REQUIRED");
    }

    [Fact]
    public void ResetPasswordValidator_PasswordUnder8Chars_ReturnsLength8To128()
    {
        var result = _resetPasswordValidator.Validate(new ResetStaffPasswordRequest("1234567"));

        AssertSingleError(result, "Password", "LENGTH_8_128");
    }

    [Fact]
    public void ResetPasswordValidator_PasswordOver128Chars_ReturnsLength8To128()
    {
        var result = _resetPasswordValidator.Validate(new ResetStaffPasswordRequest(new string('p', 129)));

        AssertSingleError(result, "Password", "LENGTH_8_128");
    }

    private static void AssertSingleError(ValidationResult result, string propertyName, string expectedMessage)
    {
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == propertyName);
        Assert.Equal(expectedMessage, error.ErrorMessage);
    }
}
