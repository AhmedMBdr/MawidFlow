using FluentValidation.Results;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Customers;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Customers;

public sealed class CustomerServiceAndValidatorTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);
    private readonly UpdateCustomerValidator _validator = new();
    private readonly FakeCustomerStore _store = new();
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(FixedUtcNow));

    private CustomerService CreateSut() => new(_store, _timeProvider);

    private static UpdateCustomerRequest ValidRequest() =>
        new(
            FullName: "سارة محمود",
            Email: "sara@example.com",
            PreferredLocale: "ar");

    [Fact]
    public void UpdateCustomerValidator_ValidRequests_Pass()
    {
        Assert.True(_validator.Validate(ValidRequest()).IsValid);
        Assert.True(_validator.Validate(ValidRequest() with { Email = null }).IsValid);
        Assert.True(_validator.Validate(ValidRequest() with { Email = string.Empty }).IsValid);
        Assert.True(_validator.Validate(ValidRequest() with { FullName = "  Al  ", PreferredLocale = "en" }).IsValid);
        Assert.True(_validator.Validate(ValidRequest() with { FullName = $"  {new string('a', 100)}  " }).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    [InlineData("  A  ")]
    public void UpdateCustomerValidator_FullNameTooShortAfterTrim_ReturnsLength2To100(string fullName)
    {
        var result = _validator.Validate(ValidRequest() with { FullName = fullName });
        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Fact]
    public void UpdateCustomerValidator_FullNameOver100AfterTrim_ReturnsLength2To100()
    {
        var result = _validator.Validate(ValidRequest() with { FullName = new string('a', 101) });
        AssertSingleError(result, "FullName", "LENGTH_2_100");
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("user@")]
    [InlineData("@example.com")]
    [InlineData("a b@example.com")]
    [InlineData("   ")]
    public void UpdateCustomerValidator_InvalidEmail_ReturnsEmailInvalid(string email)
    {
        var result = _validator.Validate(ValidRequest() with { Email = email });
        AssertSingleError(result, "Email", "EMAIL_INVALID");
    }

    [Fact]
    public void UpdateCustomerValidator_EmailOver254_ReturnsLengthMax254()
    {
        var tooLongEmail = $"{new string('a', 243)}@example.com";
        var result = _validator.Validate(ValidRequest() with { Email = tooLongEmail });
        AssertSingleError(result, "Email", "LENGTH_MAX_254");
    }

    [Theory]
    [InlineData("")]
    [InlineData("fr")]
    [InlineData("AR")]
    [InlineData("EN")]
    public void UpdateCustomerValidator_InvalidLocale_ReturnsLocaleInvalid(string locale)
    {
        var result = _validator.Validate(ValidRequest() with { PreferredLocale = locale });
        AssertSingleError(result, "PreferredLocale", "LOCALE_INVALID");
    }

    [Theory]
    [InlineData(0, 25, null)]
    [InlineData(-1, 25, null)]
    [InlineData(1, 0, null)]
    [InlineData(1, 101, null)]
    public async Task CustomerService_ListAsync_InvalidPagination_Throws400ValidationFailed(
        int page,
        int pageSize,
        string? search)
    {
        var sut = CreateSut();

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.ListAsync(search, page, pageSize));

        Assert.Equal(400, ex.Error.Status);
        Assert.Equal("validation-failed", ex.Error.Code);
        Assert.False(_store.ListCalled);
    }

    [Fact]
    public async Task CustomerService_ListAsync_SearchOver100Chars_Throws400ValidationFailed_AndValidSearchTrims()
    {
        var sut = CreateSut();

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.ListAsync(new string('a', 101)));
        Assert.Equal(400, ex.Error.Status);
        Assert.Equal("validation-failed", ex.Error.Code);
        Assert.False(_store.ListCalled);

        _store.ListResponse = new CustomerListResponse([], 1, 25, 0);
        await sut.ListAsync("  sara  ", 1, 25);
        Assert.Equal("sara", _store.CapturedSearch);
    }

    [Fact]
    public async Task CustomerService_GetByIdAsync_And_UpdateAsync_Throw404NotFoundWhenMissing()
    {
        var id = Guid.CreateVersion7();
        _store.GetByIdResult = null;
        _store.UpdateResult = null;
        var sut = CreateSut();

        var getEx = await Assert.ThrowsAsync<DomainException>(() => sut.GetByIdAsync(id));
        Assert.Equal(404, getEx.Error.Status);
        Assert.Equal("not-found", getEx.Error.Code);

        var updateEx = await Assert.ThrowsAsync<DomainException>(() => sut.UpdateAsync(id, ValidRequest()));
        Assert.Equal(404, updateEx.Error.Status);
        Assert.Equal("not-found", updateEx.Error.Code);
    }

    [Fact]
    public async Task CustomerService_GetByIdAsync_ProjectsAppointmentHistory_And_UpdateAsync_TrimsNameAndNormalizesBlankEmail()
    {
        var customerId = Guid.CreateVersion7();
        var apptId = Guid.CreateVersion7();
        _store.GetByIdResult = new CustomerDetailRecord(
            customerId,
            "سارة محمود",
            "+201001231234",
            "sara@example.com",
            "ar",
            2,
            FixedUtcNow.AddDays(-10),
            FixedUtcNow.AddDays(-1),
            [
                new AppointmentSummaryRecord(
                    apptId,
                    "MWF-2026-0009",
                    AppointmentStatus.NoShow,
                    PaymentStatus.Unpaid,
                    FixedUtcNow.AddDays(-2),
                    FixedUtcNow.AddDays(-2).AddMinutes(30),
                    Guid.CreateVersion7(),
                    "كشف",
                    "Consultation",
                    Guid.CreateVersion7(),
                    "د. سارة",
                    "Dr. Sara",
                    customerId,
                    "سارة محمود",
                    "+201001231234",
                    2,
                    300m,
                    5u)
            ]);

        var sut = CreateSut();
        var detail = await sut.GetByIdAsync(customerId);
        Assert.Equal(customerId, detail.Id);
        Assert.Equal(2, detail.NoShowCount);
        var appt = Assert.Single(detail.Appointments);
        Assert.Equal(apptId, appt.Id);
        Assert.Equal(300m, appt.PriceSnapshot);
        Assert.Equal("+201001231234", appt.CustomerPhone);

        var expectedUpdated = new CustomerDto(
            customerId,
            "سارة محمود",
            "+201001231234",
            null,
            "en",
            2,
            FixedUtcNow.AddDays(-10),
            FixedUtcNow);
        _store.UpdateResult = expectedUpdated;

        var updated = await sut.UpdateAsync(
            customerId,
            new UpdateCustomerRequest("  سارة محمود  ", "   ", "en"));

        Assert.Equal(expectedUpdated, updated);
        Assert.NotNull(_store.CapturedUpdateRequest);
        Assert.Equal("سارة محمود", _store.CapturedUpdateRequest!.FullName);
        Assert.Null(_store.CapturedUpdateRequest.Email);
        Assert.Equal("en", _store.CapturedUpdateRequest.PreferredLocale);
        Assert.Equal(FixedUtcNow, _store.CapturedNowUtc);
    }

    private static void AssertSingleError(ValidationResult result, string propertyName, string expectedMessage)
    {
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == propertyName);
        Assert.Equal(expectedMessage, error.ErrorMessage);
    }

    private sealed class FakeCustomerStore : ICustomerStore
    {
        public bool ListCalled { get; private set; }
        public string? CapturedSearch { get; private set; }
        public CustomerListResponse ListResponse { get; set; } = new([], 1, 25, 0);
        public CustomerDetailRecord? GetByIdResult { get; set; }
        public UpdateCustomerRequest? CapturedUpdateRequest { get; private set; }
        public DateTime? CapturedNowUtc { get; private set; }
        public CustomerDto? UpdateResult { get; set; }

        public Task<CustomerListResponse> ListAsync(string? search, int page, int pageSize, CancellationToken ct = default)
        {
            ListCalled = true;
            CapturedSearch = search;
            return Task.FromResult(ListResponse);
        }

        public Task<CustomerDetailRecord?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(GetByIdResult);

        public Task<CustomerDto?> UpdateAsync(Guid id, UpdateCustomerRequest request, DateTime nowUtc, CancellationToken ct = default)
        {
            CapturedUpdateRequest = request;
            CapturedNowUtc = nowUtc;
            return Task.FromResult(UpdateResult);
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
