using System.Text.Json;
using System.Text.Json.Serialization;
using FluentValidation.Results;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Appointments;

public sealed class StaffAppointmentValidatorsAndProjectorTests
{
    private static readonly JsonSerializerOptions ApiJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly CreateWalkInAppointmentValidator _walkInValidator = new();
    private readonly RescheduleAppointmentValidator _rescheduleValidator = new();
    private readonly TransitionAppointmentValidator _transitionValidator = new();
    private readonly UpdateAppointmentNotesValidator _notesValidator = new();
    private readonly UpdateAppointmentPaymentValidator _paymentValidator = new();

    private static WalkInCustomerInput ValidWalkInCustomer() =>
        new(
            FullName: "أحمد محمد",
            PhoneCountryCode: "+20",
            PhoneNational: "01001231234",
            Email: "ahmed@example.com",
            PreferredLocale: "ar");

    private static CreateWalkInAppointmentRequest ValidWalkInWithCustomerId() =>
        new(
            ServiceId: Guid.CreateVersion7(),
            ProviderId: Guid.CreateVersion7(),
            StartUtc: new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
            CustomerId: Guid.CreateVersion7(),
            Customer: null);

    private static CreateWalkInAppointmentRequest ValidWalkInWithNewCustomer() =>
        new(
            ServiceId: Guid.CreateVersion7(),
            ProviderId: Guid.CreateVersion7(),
            StartUtc: new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
            CustomerId: null,
            Customer: ValidWalkInCustomer());

    [Fact]
    public void CreateWalkInValidator_ValidCustomerIdOnlyAndCustomerOnly_Pass()
    {
        Assert.True(_walkInValidator.Validate(ValidWalkInWithCustomerId()).IsValid);
        Assert.True(_walkInValidator.Validate(ValidWalkInWithNewCustomer()).IsValid);
    }

    [Fact]
    public void CreateWalkInValidator_NeitherCustomerIdNorCustomer_Fails()
    {
        var request = ValidWalkInWithCustomerId() with { CustomerId = null, Customer = null };
        var result = _walkInValidator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "EXACTLY_ONE_CUSTOMER_SOURCE_REQUIRED");
    }

    [Fact]
    public void CreateWalkInValidator_BothCustomerIdAndCustomer_Fails()
    {
        var request = ValidWalkInWithCustomerId() with { Customer = ValidWalkInCustomer() };
        var result = _walkInValidator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.ErrorMessage == "EXACTLY_ONE_CUSTOMER_SOURCE_REQUIRED");
    }

    [Fact]
    public void CreateWalkInValidator_EmptyCustomerId_FailsWithUuidInvalid()
    {
        var request = ValidWalkInWithCustomerId() with { CustomerId = Guid.Empty };
        var result = _walkInValidator.Validate(request);

        AssertSingleError(result, "CustomerId", "UUID_INVALID");
    }

    [Fact]
    public void CreateWalkInValidator_EmptyServiceOrProviderOrDefaultStart_Fails()
    {
        AssertSingleError(
            _walkInValidator.Validate(ValidWalkInWithCustomerId() with { ServiceId = Guid.Empty }),
            "ServiceId",
            "UUID_INVALID");

        AssertSingleError(
            _walkInValidator.Validate(ValidWalkInWithCustomerId() with { ProviderId = Guid.Empty }),
            "ProviderId",
            "UUID_INVALID");

        AssertSingleError(
            _walkInValidator.Validate(ValidWalkInWithCustomerId() with { StartUtc = default }),
            "StartUtc",
            "REQUIRED");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A")]
    public void CreateWalkInValidator_InvalidNestedFullName_ReturnsLength2To100(string fullName)
    {
        var request = ValidWalkInWithNewCustomer() with { Customer = ValidWalkInCustomer() with { FullName = fullName } };
        var result = _walkInValidator.Validate(request);

        AssertSingleError(result, "Customer.FullName", "LENGTH_2_100");
    }

    [Theory]
    [InlineData("")]
    [InlineData("+33")]
    public void CreateWalkInValidator_InvalidNestedCountryCode_ReturnsCountryCodeInvalid(string code)
    {
        var request = ValidWalkInWithNewCustomer() with { Customer = ValidWalkInCustomer() with { PhoneCountryCode = code } };
        var result = _walkInValidator.Validate(request);

        AssertSingleError(result, "Customer.PhoneCountryCode", "COUNTRY_CODE_INVALID");
    }

    [Theory]
    [InlineData("")]
    [InlineData("123")]
    public void CreateWalkInValidator_InvalidNestedPhoneNational_ReturnsPhoneInvalid(string phone)
    {
        var request = ValidWalkInWithNewCustomer() with { Customer = ValidWalkInCustomer() with { PhoneNational = phone } };
        var result = _walkInValidator.Validate(request);

        AssertSingleError(result, "Customer.PhoneNational", "PHONE_INVALID");
    }

    [Fact]
    public void CreateWalkInValidator_InvalidNestedEmailAndLocale_ReturnExpectedKeys()
    {
        var badEmail = _walkInValidator.Validate(
            ValidWalkInWithNewCustomer() with { Customer = ValidWalkInCustomer() with { Email = "not-an-email" } });
        AssertSingleError(badEmail, "Customer.Email", "EMAIL_INVALID");

        var longEmail = $"{new string('a', 243)}@example.com";
        var tooLongEmail = _walkInValidator.Validate(
            ValidWalkInWithNewCustomer() with { Customer = ValidWalkInCustomer() with { Email = longEmail } });
        AssertSingleError(tooLongEmail, "Customer.Email", "LENGTH_MAX_254");

        var badLocale = _walkInValidator.Validate(
            ValidWalkInWithNewCustomer() with { Customer = ValidWalkInCustomer() with { PreferredLocale = "fr" } });
        AssertSingleError(badLocale, "Customer.PreferredLocale", "LOCALE_INVALID");
    }

    [Fact]
    public void MutationValidators_ZeroRowVersion_FailWithRequired()
    {
        var now = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        AssertSingleError(
            _rescheduleValidator.Validate(new RescheduleAppointmentRequest(now, Guid.CreateVersion7(), 0u)),
            "RowVersion",
            "REQUIRED");

        AssertSingleError(
            _transitionValidator.Validate(new TransitionAppointmentRequest(AppointmentStatus.Confirmed, null, 0u)),
            "RowVersion",
            "REQUIRED");

        AssertSingleError(
            _notesValidator.Validate(new UpdateAppointmentNotesRequest("ok", 0u)),
            "RowVersion",
            "REQUIRED");

        AssertSingleError(
            _paymentValidator.Validate(new UpdateAppointmentPaymentRequest(PaymentStatus.PaidAtDesk, 0u)),
            "RowVersion",
            "REQUIRED");
    }

    [Fact]
    public void NotesValidator_BoundaryAndScriptLiteral_PassAndOver4000Fails()
    {
        Assert.True(_notesValidator.Validate(new UpdateAppointmentNotesRequest(null, 1u)).IsValid);
        Assert.True(_notesValidator.Validate(new UpdateAppointmentNotesRequest(new string('n', 4000), 1u)).IsValid);
        Assert.True(_notesValidator.Validate(new UpdateAppointmentNotesRequest("<script>alert(1)</script>", 1u)).IsValid);

        var overLimit = _notesValidator.Validate(new UpdateAppointmentNotesRequest(new string('n', 4001), 1u));
        AssertSingleError(overLimit, "InternalNotes", "LENGTH_MAX_4000");
    }

    [Fact]
    public void TransitionAndPaymentValidators_InvalidEnumAndOver500Reason_Fail()
    {
        Assert.True(_transitionValidator.Validate(
            new TransitionAppointmentRequest(AppointmentStatus.Cancelled, new string('r', 500), 1u)).IsValid);

        var longReason = _transitionValidator.Validate(
            new TransitionAppointmentRequest(AppointmentStatus.Cancelled, new string('r', 501), 1u));
        AssertSingleError(longReason, "Reason", "LENGTH_MAX_500");

        var badStatus = _transitionValidator.Validate(
            new TransitionAppointmentRequest((AppointmentStatus)99, null, 1u));
        AssertSingleError(badStatus, "TargetStatus", "ENUM_INVALID");

        var badPayment = _paymentValidator.Validate(
            new UpdateAppointmentPaymentRequest((PaymentStatus)99, 1u));
        AssertSingleError(badPayment, "PaymentStatus", "ENUM_INVALID");
    }

    [Fact]
    public void Projector_AdminDashboardKpis_IncludesRevenueAllStatusesAndAccurateNoShowRate()
    {
        var queue = new[]
        {
            SampleSummaryRecord(AppointmentStatus.Confirmed, 250m),
            SampleSummaryRecord(AppointmentStatus.Completed, 350m),
            SampleSummaryRecord(AppointmentStatus.Cancelled, 500m),
            SampleSummaryRecord(AppointmentStatus.NoShow, 400m)
        };

        var adminKpis = StaffAppointmentProjector.ProjectDashboardKpis(queue, completed30d: 3, noShow30d: 1, revenueWeek: 1800m, StaffRoles.Admin);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(adminKpis, ApiJsonOptions));
        var root = doc.RootElement;

        Assert.Equal(4, root.GetProperty("total").GetInt32());
        Assert.Equal(0.2500m, root.GetProperty("noShowRate30d").GetDecimal());
        Assert.True(root.TryGetProperty("revenueToday", out var revToday));
        Assert.Equal(600m, revToday.GetDecimal());
        Assert.True(root.TryGetProperty("revenueWeek", out var revWeek));
        Assert.Equal(1800m, revWeek.GetDecimal());

        var byStatus = root.GetProperty("byStatus");
        foreach (var statusName in Enum.GetNames<AppointmentStatus>())
        {
            Assert.True(byStatus.TryGetProperty(statusName, out _));
        }

        Assert.Equal(1, byStatus.GetProperty(nameof(AppointmentStatus.Confirmed)).GetInt32());
        Assert.Equal(0, byStatus.GetProperty(nameof(AppointmentStatus.Pending)).GetInt32());

        var zeroDenominator = StaffAppointmentProjector.ProjectDashboardKpis([], completed30d: 0, noShow30d: 0, revenueWeek: null, StaffRoles.Admin);
        Assert.Equal(0m, zeroDenominator.NoShowRate30d);
        Assert.Equal(0m, zeroDenominator.RevenueWeek);
    }

    [Fact]
    public void Projector_Receptionist_OmitsDashboardRevenue_IncludesPricePhoneAndEmailOnAppointments()
    {
        var summaryRecord = SampleSummaryRecord(AppointmentStatus.Confirmed, 250m);
        var detailRecord = SampleDetailRecord();

        var kpis = StaffAppointmentProjector.ProjectDashboardKpis([summaryRecord], 3, 1, 1800m, StaffRoles.Receptionist);
        using var kpiDoc = JsonDocument.Parse(JsonSerializer.Serialize(kpis, ApiJsonOptions));
        Assert.False(kpiDoc.RootElement.TryGetProperty("revenueToday", out _));
        Assert.False(kpiDoc.RootElement.TryGetProperty("revenueWeek", out _));

        var summaryDto = StaffAppointmentProjector.ProjectSummary(summaryRecord, StaffRoles.Receptionist);
        using var summaryDoc = JsonDocument.Parse(JsonSerializer.Serialize(summaryDto, ApiJsonOptions));
        Assert.Equal(250m, summaryDoc.RootElement.GetProperty("priceSnapshot").GetDecimal());
        Assert.Equal("+201001231234", summaryDoc.RootElement.GetProperty("customerPhone").GetString());

        var detailDto = StaffAppointmentProjector.ProjectDetail(detailRecord, StaffRoles.Receptionist);
        using var detailDoc = JsonDocument.Parse(JsonSerializer.Serialize(detailDto, ApiJsonOptions));
        Assert.Equal(250m, detailDoc.RootElement.GetProperty("priceSnapshot").GetDecimal());
        var customer = detailDoc.RootElement.GetProperty("customer");
        Assert.Equal("+201001231234", customer.GetProperty("phone").GetString());
        Assert.Equal("patient@example.com", customer.GetProperty("email").GetString());
    }

    [Fact]
    public void Projector_Provider_OmitsRevenuePriceAndEmail_AndMasksPhone()
    {
        var summaryRecord = SampleSummaryRecord(AppointmentStatus.Confirmed, 250m);
        var detailRecord = SampleDetailRecord();

        var kpis = StaffAppointmentProjector.ProjectDashboardKpis([summaryRecord], 3, 1, 1800m, StaffRoles.Provider);
        using var kpiDoc = JsonDocument.Parse(JsonSerializer.Serialize(kpis, ApiJsonOptions));
        Assert.False(kpiDoc.RootElement.TryGetProperty("revenueToday", out _));
        Assert.False(kpiDoc.RootElement.TryGetProperty("revenueWeek", out _));

        var summaryDto = StaffAppointmentProjector.ProjectSummary(summaryRecord, StaffRoles.Provider);
        using var summaryDoc = JsonDocument.Parse(JsonSerializer.Serialize(summaryDto, ApiJsonOptions));
        Assert.False(summaryDoc.RootElement.TryGetProperty("priceSnapshot", out _));
        Assert.Equal("***1234", summaryDoc.RootElement.GetProperty("customerPhone").GetString());

        var detailDto = StaffAppointmentProjector.ProjectDetail(detailRecord, StaffRoles.Provider);
        using var detailDoc = JsonDocument.Parse(JsonSerializer.Serialize(detailDto, ApiJsonOptions));
        Assert.False(detailDoc.RootElement.TryGetProperty("priceSnapshot", out _));
        var customer = detailDoc.RootElement.GetProperty("customer");
        Assert.False(customer.TryGetProperty("email", out _));
        Assert.Equal("***1234", customer.GetProperty("phone").GetString());
    }

    private static AppointmentSummaryRecord SampleSummaryRecord(AppointmentStatus status, decimal priceSnapshot) =>
        new(
            Id: Guid.CreateVersion7(),
            ReferenceCode: "MWF-2026-0001",
            Status: status,
            PaymentStatus: PaymentStatus.Unpaid,
            StartUtc: new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc),
            EndUtc: new DateTime(2026, 12, 20, 9, 30, 0, DateTimeKind.Utc),
            ServiceId: Guid.CreateVersion7(),
            ServiceNameAr: "استشارة",
            ServiceNameEn: "Consultation",
            ProviderId: Guid.CreateVersion7(),
            ProviderNameAr: "د. سارة",
            ProviderNameEn: "Dr. Sara",
            CustomerId: Guid.CreateVersion7(),
            CustomerFullName: "منى علي",
            CustomerPhoneNormalized: "+201001231234",
            CustomerNoShowCount: 1,
            PriceSnapshot: priceSnapshot,
            RowVersion: 42u);

    private static AppointmentDetailRecord SampleDetailRecord() =>
        new(
            Id: Guid.CreateVersion7(),
            ReferenceCode: "MWF-2026-0001",
            Status: AppointmentStatus.Confirmed,
            PaymentStatus: PaymentStatus.Unpaid,
            StartUtc: new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc),
            EndUtc: new DateTime(2026, 12, 20, 9, 30, 0, DateTimeKind.Utc),
            BufferEndUtc: new DateTime(2026, 12, 20, 9, 40, 0, DateTimeKind.Utc),
            ServiceId: Guid.CreateVersion7(),
            ServiceNameAr: "استشارة",
            ServiceNameEn: "Consultation",
            ServiceDurationMinutes: 30,
            ServiceBufferMinutes: 10,
            ProviderId: Guid.CreateVersion7(),
            ProviderNameAr: "د. سارة",
            ProviderNameEn: "Dr. Sara",
            CustomerId: Guid.CreateVersion7(),
            CustomerFullName: "منى علي",
            CustomerPhoneNormalized: "+201001231234",
            CustomerEmail: "patient@example.com",
            CustomerNoShowCount: 1,
            PriceSnapshot: 250m,
            InternalNotes: "Follow up",
            CancellationReason: null,
            CancelledAtUtc: null,
            CreatedAtUtc: new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc),
            UpdatedAtUtc: new DateTime(2026, 12, 19, 8, 0, 0, DateTimeKind.Utc),
            RowVersion: 42u);

    private static void AssertSingleError(ValidationResult result, string propertyName, string expectedMessage)
    {
        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors, e => e.PropertyName == propertyName);
        Assert.Equal(expectedMessage, error.ErrorMessage);
    }
}
