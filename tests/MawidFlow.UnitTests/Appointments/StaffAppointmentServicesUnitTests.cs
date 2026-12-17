using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Appointments;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;
using Xunit;

namespace MawidFlow.UnitTests.Appointments;

public sealed class StaffAppointmentServicesUnitTests
{
    private static readonly DateTime CairoMidnightCrossingUtc = new(2026, 12, 17, 22, 30, 0, DateTimeKind.Utc);
    private static readonly TimeZoneInfo CairoTz = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");
    private static readonly Guid ServiceId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ProviderId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid OtherProviderId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid CustomerId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid StaffUserId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static readonly JsonSerializerOptions ApiJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private static readonly BusinessSettingsSnapshot DefaultSettings = new(
        NameAr: "عيادة النور",
        NameEn: "Al-Noor Clinic",
        LogoUrl: null,
        PrimaryColor: "#0F766E",
        TimeZoneId: "Africa/Cairo",
        DefaultLocale: "ar",
        Currency: "EGP",
        WhatsAppNumber: "+201099998888",
        CancellationCutoffHours: 12,
        TerminologyPreset: TerminologyPreset.DoctorPatient,
        RowVersion: 1u,
        UpdatedAtUtc: CairoMidnightCrossingUtc);

    private readonly FakeSlotDataStore _slotDataStore = new();
    private readonly FakeStaffAppointmentStore _appointmentStore = new();
    private readonly FakeAlternativeSlotFinder _alternativeFinder = new();
    private readonly FakeSettingsService _settingsService = new(DefaultSettings);
    private readonly FakeTimeZoneValidator _timeZoneValidator = new(CairoTz);
    private readonly FakeReferenceCodeGenerator _referenceCodeGenerator = new();
    private readonly FakeNotificationQueue _notificationQueue = new();
    private readonly FakeCurrentUser _currentUser = new();
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(CairoMidnightCrossingUtc));
    private readonly MawidFlowOptions _options = new() { PublicBaseUrl = "https://clinic.example.com/" };

    private AdminSlotService CreateAdminSlotSut() =>
        new(
            _slotDataStore,
            _appointmentStore,
            _settingsService,
            _timeZoneValidator,
            new SlotCalculationEngine(_timeProvider, _options));

    private StaffAppointmentService CreateStaffAppointmentSut() =>
        new(
            _appointmentStore,
            _alternativeFinder,
            _settingsService,
            _timeZoneValidator,
            _referenceCodeGenerator,
            _notificationQueue,
            _currentUser,
            _timeProvider,
            _options);

    [Theory]
    [InlineData("")]
    [InlineData("2026/12/18")]
    [InlineData("18-12-2026")]
    [InlineData("2026-02-30")]
    public async Task AdminSlotService_MalformedDate_Throws400ValidationFailed(string date)
    {
        var sut = CreateAdminSlotSut();

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            sut.GetAdminSlotsAsync(ServiceId, ProviderId, date, excludeAppointmentId: null));

        Assert.Equal(400, ex.Error.Status);
        Assert.Equal("validation-failed", ex.Error.Code);
        Assert.NotNull(ex.Error.Extensions);
        var errors = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(ex.Error.Extensions["errors"]);
        Assert.Equal(["DATE_FORMAT_INVALID"], errors["date"]);
    }

    [Fact]
    public async Task AdminSlotService_UsesStaffMode_AllowsBackdateWithinWindowAndExcludeAppointmentId()
    {
        // Now = 2026-12-18 00:30 Cairo (2026-12-17 22:30Z). WalkInBackdateMinutes = 15 => 00:15 Cairo is allowed.
        var apptId = Guid.CreateVersion7();
        var occupiedStartUtc = new DateTime(2026, 12, 17, 22, 15, 0, DateTimeKind.Utc); // 00:15 Cairo
        var occupiedBufferEndUtc = occupiedStartUtc.AddMinutes(30);

        _slotDataStore.BundleToReturn = new SlotDataBundle(
            ServiceIsActive: true,
            ServiceDurationMinutes: 30,
            ServiceBufferMinutes: 0,
            ServicePrice: 300m,
            ProviderIsActive: true,
            IsProviderLinked: true,
            WorkingHours:
            [
                new WorkingHour
                {
                    Id = Guid.CreateVersion7(),
                    ProviderId = ProviderId,
                    DayOfWeek = (short)DayOfWeek.Friday,
                    StartTime = new TimeOnly(0, 0),
                    EndTime = new TimeOnly(1, 30)
                }
            ],
            ExistingAppointments:
            [
                new ExistingAppointmentSlot(apptId, occupiedStartUtc, occupiedBufferEndUtc, AppointmentStatus.Confirmed)
            ],
            BlockedSlots: []);

        var sut = CreateAdminSlotSut();

        var withoutExclude = await sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: null);
        Assert.DoesNotContain(withoutExclude.Slots, s => s.StartUtc == occupiedStartUtc);
        Assert.Contains(withoutExclude.Slots, s => s.StartUtc == new DateTime(2026, 12, 17, 22, 45, 0, DateTimeKind.Utc));

        var withExclude = await sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: apptId);
        Assert.Contains(withExclude.Slots, s => s.StartUtc == occupiedStartUtc);
        Assert.DoesNotContain(withExclude.Slots, s => s.StartUtc == new DateTime(2026, 12, 17, 22, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task AdminSlotService_InactiveServiceWithoutExcludeAppointment_Throws422ProviderServiceMismatch()
    {
        _slotDataStore.BundleToReturn = null;
        var sut = CreateAdminSlotSut();
        var notFoundEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: null));
        Assert.Equal(404, notFoundEx.Error.Status);

        _slotDataStore.BundleToReturn = CreateValidBundle(serviceIsActive: false, providerIsActive: true, isLinked: true);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: null));

        Assert.Equal(422, ex.Error.Status);
        Assert.Equal("provider-service-mismatch", ex.Error.Code);
    }

    [Fact]
    public async Task AdminSlotService_InactiveServiceWithMatchingExcludeAppointment_Succeeds_WhileInactiveOrUnlinkedProviderStillFails()
    {
        var apptId = Guid.CreateVersion7();
        _appointmentStore.AppointmentServiceIds[apptId] = ServiceId;
        _slotDataStore.BundleToReturn = CreateValidBundle(serviceIsActive: false, providerIsActive: true, isLinked: true);

        var sut = CreateAdminSlotSut();
        var result = await sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: apptId);
        Assert.Equal("2026-12-18", result.Date);
        Assert.NotEmpty(result.Slots);

        _slotDataStore.BundleToReturn = CreateValidBundle(serviceIsActive: false, providerIsActive: false, isLinked: true);
        var inactiveProviderEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: apptId));
        Assert.Equal("provider-service-mismatch", inactiveProviderEx.Error.Code);

        _slotDataStore.BundleToReturn = CreateValidBundle(serviceIsActive: false, providerIsActive: true, isLinked: false);
        var unlinkedProviderEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: apptId));
        Assert.Equal("provider-service-mismatch", unlinkedProviderEx.Error.Code);

        var otherServiceApptId = Guid.CreateVersion7();
        _appointmentStore.AppointmentServiceIds[otherServiceApptId] = Guid.CreateVersion7();
        _slotDataStore.BundleToReturn = CreateValidBundle(serviceIsActive: false, providerIsActive: true, isLinked: true);
        var wrongServiceEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.GetAdminSlotsAsync(ServiceId, ProviderId, "2026-12-18", excludeAppointmentId: otherServiceApptId));
        Assert.Equal("provider-service-mismatch", wrongServiceEx.Error.Code);
    }

    [Fact]
    public async Task GetTodayDashboardAsync_CairoMidnightCrossing_ComputesExactCalendarDayUtcWindowsAndRoleScopes()
    {
        _appointmentStore.TodayDashboardResult = new TodayDashboardData(
            Queue: [SampleSummaryRecord(AppointmentStatus.Confirmed, 250m, ProviderId)],
            Completed30d: 3,
            NoShow30d: 1,
            RevenueWeek: 1200m);

        var sut = CreateStaffAppointmentSut();

        // 1. Admin
        _currentUser.Role = StaffRoles.Admin;
        _currentUser.ProviderId = null;
        var adminDashboard = await sut.GetTodayDashboardAsync();

        Assert.Equal("2026-12-18", adminDashboard.Date);
        Assert.Equal("Africa/Cairo", adminDashboard.TimeZoneId);
        var adminQuery = _appointmentStore.CapturedDashboardCalls[0];
        Assert.Equal(new DateTime(2026, 12, 17, 22, 0, 0, DateTimeKind.Utc), adminQuery.TodayStartUtc);
        Assert.Equal(new DateTime(2026, 12, 18, 22, 0, 0, DateTimeKind.Utc), adminQuery.TodayEndUtc);
        Assert.Equal(new DateTime(2026, 12, 11, 22, 0, 0, DateTimeKind.Utc), adminQuery.Trailing7dStartUtc);
        Assert.Equal(new DateTime(2026, 11, 18, 22, 0, 0, DateTimeKind.Utc), adminQuery.Trailing30dStartUtc);
        Assert.Null(adminQuery.ScopedProviderId);
        Assert.True(adminQuery.IncludeRevenueWeek);
        Assert.Equal(250m, adminDashboard.Kpis.RevenueToday);
        Assert.Equal(1200m, adminDashboard.Kpis.RevenueWeek);

        // 2. Receptionist
        _currentUser.Role = StaffRoles.Receptionist;
        _currentUser.ProviderId = null;
        var receptionistDashboard = await sut.GetTodayDashboardAsync();
        var receptionistQuery = _appointmentStore.CapturedDashboardCalls[1];
        Assert.Null(receptionistQuery.ScopedProviderId);
        Assert.False(receptionistQuery.IncludeRevenueWeek);
        Assert.Null(receptionistDashboard.Kpis.RevenueToday);
        Assert.Null(receptionistDashboard.Kpis.RevenueWeek);

        // 3. Provider
        _currentUser.Role = StaffRoles.Provider;
        _currentUser.ProviderId = ProviderId;
        var providerDashboard = await sut.GetTodayDashboardAsync();
        var providerQuery = _appointmentStore.CapturedDashboardCalls[2];
        Assert.Equal(ProviderId, providerQuery.ScopedProviderId);
        Assert.False(providerQuery.IncludeRevenueWeek);
        Assert.Null(providerDashboard.Kpis.RevenueToday);
        Assert.Null(providerDashboard.Kpis.RevenueWeek);
        using var jsonDoc = JsonDocument.Parse(JsonSerializer.Serialize(providerDashboard, ApiJsonOptions));
        Assert.False(jsonDoc.RootElement.GetProperty("kpis").TryGetProperty("revenueToday", out _));
        Assert.False(jsonDoc.RootElement.GetProperty("kpis").TryGetProperty("revenueWeek", out _));
        Assert.Equal("***1234", providerDashboard.Queue[0].CustomerPhone);
    }

    [Fact]
    public async Task ListAsync_InvalidInputs_Throw400ValidationFailed()
    {
        var sut = CreateStaffAppointmentSut();
        var from = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

        var invalidQueries = new[]
        {
            new AdminAppointmentListQuery(null, from.AddDays(1), null, null, null),
            new AdminAppointmentListQuery(from, null, null, null, null),
            new AdminAppointmentListQuery(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Unspecified), from.AddDays(1), null, null, null),
            new AdminAppointmentListQuery(from, new DateTime(2026, 12, 2, 0, 0, 0, DateTimeKind.Unspecified), null, null, null),
            new AdminAppointmentListQuery(from.AddDays(2), from, null, null, null),
            new AdminAppointmentListQuery(from, from.AddDays(32), null, null, null),
            new AdminAppointmentListQuery(from, from.AddDays(1), null, null, null, Page: 0),
            new AdminAppointmentListQuery(from, from.AddDays(1), null, null, null, PageSize: 101),
            new AdminAppointmentListQuery(from, from.AddDays(1), null, null, new string('a', 101))
        };

        foreach (var query in invalidQueries)
        {
            var ex = await Assert.ThrowsAsync<DomainException>(() => sut.ListAsync(query));
            Assert.Equal(400, ex.Error.Status);
            Assert.Equal("validation-failed", ex.Error.Code);
            if (query.Search is { Length: > 100 })
            {
                var errors = Assert.IsAssignableFrom<IReadOnlyDictionary<string, string[]>>(ex.Error.Extensions!["errors"]);
                Assert.Equal(["LENGTH_MAX_100"], errors["search"]);
            }
        }

        Assert.Empty(_appointmentStore.CapturedListCalls);
    }

    [Fact]
    public async Task ListAsync_Exact31DayRangeAndLocalTimes_NormalizesToUtc_AndProviderIgnoresQueryProviderId()
    {
        var fromLocal = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc).ToLocalTime();
        var toLocal = fromLocal.AddDays(31);
        _appointmentStore.ListResult = new AppointmentListData(
            [SampleSummaryRecord(AppointmentStatus.Confirmed, 300m, ProviderId)],
            Total: 1);

        _currentUser.Role = StaffRoles.Provider;
        _currentUser.ProviderId = ProviderId;

        var sut = CreateStaffAppointmentSut();
        var response = await sut.ListAsync(new AdminAppointmentListQuery(
            FromUtc: fromLocal,
            ToUtc: toLocal,
            ProviderId: OtherProviderId,
            Status: AppointmentStatus.Confirmed,
            Search: "  MWF-2026  ",
            Page: 1,
            PageSize: 25));

        var call = Assert.Single(_appointmentStore.CapturedListCalls);
        Assert.Equal(DateTimeKind.Utc, call.Query.FromUtc!.Value.Kind);
        Assert.Equal(DateTimeKind.Utc, call.Query.ToUtc!.Value.Kind);
        Assert.Equal(TimeSpan.FromDays(31), call.Query.ToUtc.Value - call.Query.FromUtc.Value);
        Assert.Equal(ProviderId, call.ScopedProviderId);
        Assert.Equal(ProviderId, call.Query.ProviderId);
        Assert.Equal("MWF-2026", call.Query.Search);
        Assert.Single(response.Items);
        Assert.Null(response.Items[0].PriceSnapshot);
        Assert.Equal("***1234", response.Items[0].CustomerPhone);
    }

    [Fact]
    public async Task CreateWalkInAsync_WhenStartUtcUnspecified_Throws422SlotUnavailable()
    {
        var sut = CreateStaffAppointmentSut();
        var request = new CreateWalkInAppointmentRequest(
            ServiceId,
            ProviderId,
            new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Unspecified),
            CustomerId,
            null);

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.CreateWalkInAsync(request));

        Assert.Equal(422, ex.Error.Status);
        Assert.Equal("slot-unavailable", ex.Error.Code);
        Assert.Empty(_appointmentStore.CapturedWalkInInputs);

        var rescheduleEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.RescheduleAsync(
                Guid.CreateVersion7(),
                new RescheduleAppointmentRequest(
                    new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Unspecified),
                    ProviderId,
                    1u)));
        Assert.Equal(422, rescheduleEx.Error.Status);
        Assert.Equal("slot-unavailable", rescheduleEx.Error.Code);
        Assert.Null(_appointmentStore.LastRescheduleCommand);
    }

    [Fact]
    public async Task CreateWalkInAsync_RetriesReferenceCodeUpTo5TimesAndThrowsInvalidOperationOn5th()
    {
        _referenceCodeGenerator.Enqueue("MWF-2026-0001", "MWF-2026-0002", "MWF-2026-0003", "MWF-2026-0004", "MWF-2026-0005");
        for (var i = 0; i < 5; i++)
        {
            _appointmentStore.EnqueueWalkInFailure(new ReferenceCodeCollisionException());
        }

        var sut = CreateStaffAppointmentSut();
        var request = ValidWalkInWithCustomerId();

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.CreateWalkInAsync(request));
        Assert.Equal(5, _appointmentStore.CapturedWalkInInputs.Count);
        Assert.Empty(_notificationQueue.EnqueuedIds);
    }

    [Fact]
    public async Task CreateWalkInAsync_RetriesCustomerPhoneCollisionOnceAndThrowsConcurrencyConflictOn2nd()
    {
        _referenceCodeGenerator.Enqueue("MWF-2026-0001");
        _appointmentStore.EnqueueWalkInFailure(new CustomerPhoneCollisionException());
        _appointmentStore.EnqueueWalkInFailure(new CustomerPhoneCollisionException());

        var sut = CreateStaffAppointmentSut();
        var request = new CreateWalkInAppointmentRequest(
            ServiceId,
            ProviderId,
            new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc),
            CustomerId: null,
            Customer: new WalkInCustomerInput("  منى علي  ", "+20", "01001231234", "  mona@example.com  ", "ar"));

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() => sut.CreateWalkInAsync(request));
        Assert.Equal(2, _appointmentStore.CapturedWalkInInputs.Count);
        Assert.Equal("+201001231234", _appointmentStore.CapturedWalkInInputs[0].CustomerPhoneNormalized);
        Assert.Equal("منى علي", _appointmentStore.CapturedWalkInInputs[0].CustomerFullName);
        Assert.Equal("mona@example.com", _appointmentStore.CapturedWalkInInputs[0].CustomerEmail);
        Assert.Empty(_notificationQueue.EnqueuedIds);
    }

    [Fact]
    public async Task CreateWalkInAsync_SlotConflict_FindsStaffAlternativesAndThrows409_WhileSuccessEnqueuesEmail()
    {
        var startUtc = new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);
        var alternatives = new List<SlotAlternative>
        {
            new(ProviderId, "د. سارة", "Dr. Sara", startUtc.AddMinutes(15), startUtc.AddMinutes(45))
        };
        _alternativeFinder.ResultToReturn = alternatives;
        _referenceCodeGenerator.Enqueue("MWF-2026-1001", "MWF-2026-1002");
        _appointmentStore.EnqueueWalkInFailure(new SlotConflictException());

        var sut = CreateStaffAppointmentSut();
        var conflictEx = await Assert.ThrowsAsync<DomainException>(() => sut.CreateWalkInAsync(ValidWalkInWithCustomerId(startUtc)));

        Assert.Equal(409, conflictEx.Error.Status);
        Assert.Equal("slot-conflict", conflictEx.Error.Code);
        Assert.Equal(alternatives, conflictEx.Error.Extensions!["alternatives"]);
        var finderCall = Assert.Single(_alternativeFinder.Calls);
        Assert.Equal(ServiceId, finderCall.ServiceId);
        Assert.Equal(ProviderId, finderCall.RequestedProviderId);
        Assert.Equal(SlotQueryMode.Staff, finderCall.Mode);
        Assert.Null(finderCall.ExcludeAppointmentId);
        Assert.False(finderCall.AllowInactiveService);
        Assert.Empty(_notificationQueue.EnqueuedIds);

        var emailId = Guid.CreateVersion7();
        _appointmentStore.EnqueueWalkInSuccess(new WalkInCommitResult(SampleDetailRecord("MWF-2026-1002"), emailId));

        var created = await sut.CreateWalkInAsync(ValidWalkInWithCustomerId(startUtc));
        Assert.Equal("MWF-2026-1002", created.ReferenceCode);
        Assert.Equal([emailId], _notificationQueue.EnqueuedIds);
        Assert.Equal("https://clinic.example.com/manage/MWF-2026-1002", _appointmentStore.CapturedWalkInInputs[1].ManageUrl);
    }

    [Fact]
    public async Task RescheduleAsync_SlotConflict_LooksUpServiceIdAndFindsStaffAlternativesExcludingAppointment_AndSuccessEnqueuesEmail()
    {
        var apptId = Guid.CreateVersion7();
        var newStartUtc = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        var alternatives = new List<SlotAlternative>
        {
            new(OtherProviderId, "د. عمر", "Dr. Omar", newStartUtc, newStartUtc.AddMinutes(30))
        };
        _appointmentStore.AppointmentServiceIds[apptId] = ServiceId;
        _alternativeFinder.ResultToReturn = alternatives;
        _appointmentStore.RescheduleException = new SlotConflictException();

        var sut = CreateStaffAppointmentSut();
        var request = new RescheduleAppointmentRequest(newStartUtc, OtherProviderId, 7u);

        var ex = await Assert.ThrowsAsync<DomainException>(() => sut.RescheduleAsync(apptId, request));

        Assert.Equal(409, ex.Error.Status);
        Assert.Equal("slot-conflict", ex.Error.Code);
        Assert.Equal(alternatives, ex.Error.Extensions!["alternatives"]);
        var finderCall = Assert.Single(_alternativeFinder.Calls);
        Assert.Equal(ServiceId, finderCall.ServiceId);
        Assert.Equal(OtherProviderId, finderCall.RequestedProviderId);
        Assert.Equal(newStartUtc, finderCall.RequestedStartUtc);
        Assert.Equal(SlotQueryMode.Staff, finderCall.Mode);
        Assert.Equal(apptId, finderCall.ExcludeAppointmentId);
        Assert.True(finderCall.AllowInactiveService);
        Assert.Empty(_notificationQueue.EnqueuedIds);

        _appointmentStore.RescheduleException = null;
        var emailId = Guid.CreateVersion7();
        _appointmentStore.RescheduleResult = new RescheduleCommitResult(SampleDetailRecord("MWF-2026-3003"), emailId);

        var updated = await sut.RescheduleAsync(apptId, request);
        Assert.Equal("MWF-2026-3003", updated.ReferenceCode);
        Assert.Equal([emailId], _notificationQueue.EnqueuedIds);
        Assert.Equal("https://clinic.example.com/", _appointmentStore.LastRescheduleCommand!.PublicBaseUrl);
    }

    [Fact]
    public async Task TransitionAsync_MapsCallerRoleToAppointmentActor_AndEnqueuesEmailPostCommit()
    {
        var apptId = Guid.CreateVersion7();
        var emailId = Guid.CreateVersion7();
        var sut = CreateStaffAppointmentSut();

        _currentUser.Role = StaffRoles.Admin;
        _currentUser.ProviderId = null;
        _appointmentStore.TransitionResult = new TransitionCommitResult(SampleDetailRecord("MWF-2026-4001"), emailId);
        await sut.TransitionAsync(apptId, new TransitionAppointmentRequest(AppointmentStatus.Confirmed, null, 3u));
        Assert.Equal(new AppointmentActor(AppointmentActorRole.Admin), _appointmentStore.CapturedTransitionCommands[0].Actor);
        Assert.Equal("https://clinic.example.com/", _appointmentStore.CapturedTransitionCommands[0].PublicBaseUrl);
        Assert.Equal([emailId], _notificationQueue.EnqueuedIds);

        _currentUser.Role = StaffRoles.Receptionist;
        _appointmentStore.TransitionResult = new TransitionCommitResult(SampleDetailRecord("MWF-2026-4001"), null);
        await sut.TransitionAsync(apptId, new TransitionAppointmentRequest(AppointmentStatus.CheckedIn, null, 4u));
        Assert.Equal(new AppointmentActor(AppointmentActorRole.Receptionist), _appointmentStore.CapturedTransitionCommands[1].Actor);
        Assert.Single(_notificationQueue.EnqueuedIds);

        _currentUser.Role = StaffRoles.Provider;
        _currentUser.ProviderId = ProviderId;
        var providerResult = await sut.TransitionAsync(apptId, new TransitionAppointmentRequest(AppointmentStatus.Completed, null, 5u));
        Assert.Equal(new AppointmentActor(AppointmentActorRole.Provider, ProviderId), _appointmentStore.CapturedTransitionCommands[2].Actor);
        Assert.Null(providerResult.PriceSnapshot);
        Assert.Null(providerResult.Customer.Email);
        Assert.Equal("***1234", providerResult.Customer.Phone);
    }

    [Fact]
    public async Task UpdatePaymentAsync_AndConstructor_HaveZeroDependencyOnIPaymentGateway()
    {
        var ctorParamTypes = typeof(StaffAppointmentService)
            .GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .ToArray();
        Assert.DoesNotContain(typeof(IPaymentGateway), ctorParamTypes);

        var fieldTypes = typeof(StaffAppointmentService)
            .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
            .Select(f => f.FieldType)
            .ToArray();
        Assert.DoesNotContain(typeof(IPaymentGateway), fieldTypes);

        var apptId = Guid.CreateVersion7();
        _appointmentStore.UpdatePaymentResult = SampleDetailRecord("MWF-2026-5001");
        var sut = CreateStaffAppointmentSut();

        var updated = await sut.UpdatePaymentAsync(apptId, new UpdateAppointmentPaymentRequest(PaymentStatus.PaidAtDesk, 9u));
        Assert.Equal("MWF-2026-5001", updated.ReferenceCode);
        Assert.NotNull(_appointmentStore.LastPaymentCommand);
        Assert.Equal(PaymentStatus.PaidAtDesk, _appointmentStore.LastPaymentCommand!.PaymentStatus);
    }

    [Fact]
    public async Task GetByIdAsync_And_UpdateNotesAsync_ScopeProviderAndThrow404WhenStoreReturnsNull()
    {
        var apptId = Guid.CreateVersion7();
        _currentUser.Role = StaffRoles.Provider;
        _currentUser.ProviderId = ProviderId;
        _appointmentStore.ByIdResult = null;

        var sut = CreateStaffAppointmentSut();
        var notFoundEx = await Assert.ThrowsAsync<DomainException>(() => sut.GetByIdAsync(apptId));
        Assert.Equal(404, notFoundEx.Error.Status);
        Assert.Equal(ProviderId, _appointmentStore.LastGetByIdScopedProviderId);

        _appointmentStore.UpdateNotesResult = SampleDetailRecord("MWF-2026-6001");
        var notesResult = await sut.UpdateNotesAsync(apptId, new UpdateAppointmentNotesRequest("  note  ", 3u));
        Assert.Equal(ProviderId, _appointmentStore.LastNotesCommand!.ScopedProviderId);
        Assert.Equal("***1234", notesResult.Customer.Phone);
        Assert.Null(notesResult.PriceSnapshot);
    }

    [Fact]
    public async Task ProviderCaller_MissingProviderIdOrCallingDeskOnlyOperations_Throws403Forbidden()
    {
        var sut = CreateStaffAppointmentSut();

        _currentUser.Role = StaffRoles.Provider;
        _currentUser.ProviderId = null;
        var missingClaimEx = await Assert.ThrowsAsync<DomainException>(() => sut.GetTodayDashboardAsync());
        Assert.Equal(403, missingClaimEx.Error.Status);

        _currentUser.ProviderId = ProviderId;
        var walkInEx = await Assert.ThrowsAsync<DomainException>(() => sut.CreateWalkInAsync(ValidWalkInWithCustomerId()));
        Assert.Equal(403, walkInEx.Error.Status);

        var rescheduleEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.RescheduleAsync(Guid.CreateVersion7(), new RescheduleAppointmentRequest(CairoMidnightCrossingUtc, ProviderId, 1u)));
        Assert.Equal(403, rescheduleEx.Error.Status);

        var paymentEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.UpdatePaymentAsync(Guid.CreateVersion7(), new UpdateAppointmentPaymentRequest(PaymentStatus.PaidAtDesk, 1u)));
        Assert.Equal(403, paymentEx.Error.Status);
    }

    private static SlotDataBundle CreateValidBundle(bool serviceIsActive, bool providerIsActive, bool isLinked) =>
        new(
            ServiceIsActive: serviceIsActive,
            ServiceDurationMinutes: 30,
            ServiceBufferMinutes: 10,
            ServicePrice: 300m,
            ProviderIsActive: providerIsActive,
            IsProviderLinked: isLinked,
            WorkingHours:
            [
                new WorkingHour
                {
                    Id = Guid.CreateVersion7(),
                    ProviderId = ProviderId,
                    DayOfWeek = (short)DayOfWeek.Friday,
                    StartTime = new TimeOnly(8, 0),
                    EndTime = new TimeOnly(10, 0)
                }
            ],
            ExistingAppointments: [],
            BlockedSlots: []);

    private static CreateWalkInAppointmentRequest ValidWalkInWithCustomerId(DateTime? startUtc = null) =>
        new(
            ServiceId,
            ProviderId,
            startUtc ?? new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc),
            CustomerId,
            null);

    private static AppointmentSummaryRecord SampleSummaryRecord(AppointmentStatus status, decimal price, Guid providerId) =>
        new(
            Id: Guid.CreateVersion7(),
            ReferenceCode: "MWF-2026-0001",
            Status: status,
            PaymentStatus: PaymentStatus.Unpaid,
            StartUtc: new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc),
            EndUtc: new DateTime(2026, 12, 18, 9, 30, 0, DateTimeKind.Utc),
            ServiceId: ServiceId,
            ServiceNameAr: "استشارة",
            ServiceNameEn: "Consultation",
            ProviderId: providerId,
            ProviderNameAr: "د. سارة",
            ProviderNameEn: "Dr. Sara",
            CustomerId: CustomerId,
            CustomerFullName: "منى علي",
            CustomerPhoneNormalized: "+201001231234",
            CustomerNoShowCount: 1,
            PriceSnapshot: price,
            RowVersion: 1u);

    private static AppointmentDetailRecord SampleDetailRecord(string referenceCode) =>
        new(
            Id: Guid.CreateVersion7(),
            ReferenceCode: referenceCode,
            Status: AppointmentStatus.Confirmed,
            PaymentStatus: PaymentStatus.Unpaid,
            StartUtc: new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc),
            EndUtc: new DateTime(2026, 12, 18, 9, 30, 0, DateTimeKind.Utc),
            BufferEndUtc: new DateTime(2026, 12, 18, 9, 40, 0, DateTimeKind.Utc),
            ServiceId: ServiceId,
            ServiceNameAr: "استشارة",
            ServiceNameEn: "Consultation",
            ServiceDurationMinutes: 30,
            ServiceBufferMinutes: 10,
            ProviderId: ProviderId,
            ProviderNameAr: "د. سارة",
            ProviderNameEn: "Dr. Sara",
            CustomerId: CustomerId,
            CustomerFullName: "منى علي",
            CustomerPhoneNormalized: "+201001231234",
            CustomerEmail: "mona@example.com",
            CustomerNoShowCount: 1,
            PriceSnapshot: 300m,
            InternalNotes: null,
            CancellationReason: null,
            CancelledAtUtc: null,
            CreatedAtUtc: CairoMidnightCrossingUtc,
            UpdatedAtUtc: CairoMidnightCrossingUtc,
            RowVersion: 1u);

    private sealed class FakeSlotDataStore : ISlotDataStore
    {
        public SlotDataBundle? BundleToReturn { get; set; }

        public Task<SlotDataBundle?> LoadAsync(
            Guid serviceId,
            Guid providerId,
            short dayOfWeek,
            DateTime windowStartUtc,
            DateTime windowEndUtc,
            CancellationToken ct = default) =>
            Task.FromResult(BundleToReturn);
    }

    private sealed class FakeStaffAppointmentStore : IStaffAppointmentStore
    {
        private readonly Queue<Func<WalkInCommitResult>> _walkInOutcomes = new();

        public Dictionary<Guid, Guid> AppointmentServiceIds { get; } = new();
        public List<(DateTime TodayStartUtc, DateTime TodayEndUtc, DateTime Trailing30dStartUtc, DateTime Trailing7dStartUtc, Guid? ScopedProviderId, bool IncludeRevenueWeek)> CapturedDashboardCalls { get; } = [];
        public TodayDashboardData TodayDashboardResult { get; set; } = new([], 0, 0, null);
        public List<(AdminAppointmentListQuery Query, Guid? ScopedProviderId)> CapturedListCalls { get; } = [];
        public AppointmentListData ListResult { get; set; } = new([], 0);
        public AppointmentDetailRecord? ByIdResult { get; set; }
        public Guid? LastGetByIdScopedProviderId { get; private set; }
        public List<WalkInAttemptInput> CapturedWalkInInputs { get; } = [];
        public Exception? RescheduleException { get; set; }
        public RescheduleAppointmentCommand? LastRescheduleCommand { get; private set; }
        public RescheduleCommitResult? RescheduleResult { get; set; }
        public List<TransitionAppointmentCommand> CapturedTransitionCommands { get; } = [];
        public TransitionCommitResult? TransitionResult { get; set; }
        public UpdateAppointmentNotesCommand? LastNotesCommand { get; private set; }
        public AppointmentDetailRecord? UpdateNotesResult { get; set; }
        public UpdateAppointmentPaymentCommand? LastPaymentCommand { get; private set; }
        public AppointmentDetailRecord? UpdatePaymentResult { get; set; }

        public void EnqueueWalkInFailure(Exception ex) => _walkInOutcomes.Enqueue(() => throw ex);
        public void EnqueueWalkInSuccess(WalkInCommitResult result) => _walkInOutcomes.Enqueue(() => result);

        public Task<Guid?> FindAppointmentServiceIdAsync(Guid appointmentId, CancellationToken ct = default) =>
            Task.FromResult(AppointmentServiceIds.TryGetValue(appointmentId, out var serviceId) ? serviceId : (Guid?)null);

        public Task<TodayDashboardData> GetTodayDashboardAsync(
            DateTime todayStartUtc,
            DateTime todayEndUtc,
            DateTime trailing30dStartUtc,
            DateTime trailing7dStartUtc,
            Guid? scopedProviderId,
            bool includeRevenueWeek,
            CancellationToken ct = default)
        {
            CapturedDashboardCalls.Add((todayStartUtc, todayEndUtc, trailing30dStartUtc, trailing7dStartUtc, scopedProviderId, includeRevenueWeek));
            return Task.FromResult(TodayDashboardResult);
        }

        public Task<AppointmentListData> ListAsync(
            AdminAppointmentListQuery query,
            Guid? scopedProviderId,
            CancellationToken ct = default)
        {
            CapturedListCalls.Add((query, scopedProviderId));
            return Task.FromResult(ListResult);
        }

        public Task<AppointmentDetailRecord?> GetByIdAsync(Guid id, Guid? scopedProviderId, CancellationToken ct = default)
        {
            LastGetByIdScopedProviderId = scopedProviderId;
            return Task.FromResult(ByIdResult);
        }

        public Task<WalkInCommitResult> CreateWalkInAttemptAsync(WalkInAttemptInput input, CancellationToken ct = default)
        {
            CapturedWalkInInputs.Add(input);
            return Task.FromResult(_walkInOutcomes.Dequeue()());
        }

        public Task<RescheduleCommitResult> RescheduleAsync(RescheduleAppointmentCommand command, CancellationToken ct = default)
        {
            LastRescheduleCommand = command;
            if (RescheduleException is not null)
            {
                throw RescheduleException;
            }

            return Task.FromResult(RescheduleResult!);
        }

        public Task<TransitionCommitResult> TransitionAsync(TransitionAppointmentCommand command, CancellationToken ct = default)
        {
            CapturedTransitionCommands.Add(command);
            return Task.FromResult(TransitionResult!);
        }

        public Task<AppointmentDetailRecord> UpdateNotesAsync(UpdateAppointmentNotesCommand command, CancellationToken ct = default)
        {
            LastNotesCommand = command;
            return Task.FromResult(UpdateNotesResult!);
        }

        public Task<AppointmentDetailRecord> UpdatePaymentAsync(UpdateAppointmentPaymentCommand command, CancellationToken ct = default)
        {
            LastPaymentCommand = command;
            return Task.FromResult(UpdatePaymentResult!);
        }
    }

    private sealed class FakeAlternativeSlotFinder : IAlternativeSlotFinder
    {
        public List<(Guid ServiceId, Guid RequestedProviderId, DateTime RequestedStartUtc, SlotQueryMode Mode, Guid? ExcludeAppointmentId, bool AllowInactiveService)> Calls { get; } = [];
        public IReadOnlyList<SlotAlternative> ResultToReturn { get; set; } = [];

        public Task<IReadOnlyList<SlotAlternative>> FindAlternativesAsync(
            Guid serviceId,
            Guid requestedProviderId,
            DateTime requestedStartUtc,
            TimeZoneInfo businessTimeZone,
            SlotQueryMode mode,
            Guid? excludeAppointmentId = null,
            bool allowInactiveService = false,
            CancellationToken ct = default)
        {
            Calls.Add((serviceId, requestedProviderId, requestedStartUtc, mode, excludeAppointmentId, allowInactiveService));
            return Task.FromResult(ResultToReturn);
        }
    }

    private sealed class FakeSettingsService(BusinessSettingsSnapshot snapshot) : IBusinessSettingsService
    {
        public Task<BusinessSettingsSnapshot> GetCurrentAsync(CancellationToken ct = default) => Task.FromResult(snapshot);
        public Task<PublicSettingsResponse> GetPublicAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminSettingsResponse> GetAdminAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminSettingsResponse> UpdateAsync(UpdateBusinessSettingsRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeTimeZoneValidator(TimeZoneInfo tz) : ITimeZoneValidator
    {
        public bool IsValidIanaTimeZone(string timeZoneId) => true;
        public TimeZoneInfo ResolveOrThrow(string timeZoneId) => tz;
    }

    private sealed class FakeReferenceCodeGenerator : IReferenceCodeGenerator
    {
        private readonly Queue<string> _codes = new();

        public void Enqueue(params string[] codes)
        {
            foreach (var code in codes)
            {
                _codes.Enqueue(code);
            }
        }

        public string Generate(DateTime utcNow, TimeZoneInfo businessTimeZone) => _codes.Dequeue();
        public string GenerateForYear(int businessLocalYear) => _codes.Dequeue();
    }

    private sealed class FakeNotificationQueue : INotificationQueue
    {
        public List<Guid> EnqueuedIds { get; } = [];

        public ValueTask EnqueueAsync(Guid notificationLogId, CancellationToken ct = default)
        {
            EnqueuedIds.Add(notificationLogId);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeCurrentUser : ICurrentUser
    {
        public Guid? UserId { get; set; } = StaffUserId;
        public Guid? ProviderId { get; set; }
        public string? Role { get; set; } = StaffRoles.Admin;
        public string? FullName { get; set; } = "Staff User";
        public bool IsAuthenticated { get; set; } = true;
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
