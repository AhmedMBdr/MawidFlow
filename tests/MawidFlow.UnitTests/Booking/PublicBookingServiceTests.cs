using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;
using Xunit;

namespace MawidFlow.UnitTests.Booking;

public sealed class PublicBookingServiceTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 6, 1, 8, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SlotStartUtc = new(2026, 6, 2, 10, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SlotEndUtc = new(2026, 6, 2, 10, 30, 0, DateTimeKind.Utc);
    private static readonly TimeZoneInfo CairoTz = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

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
        UpdatedAtUtc: FixedUtcNow);

    private readonly FakePublicBookingStore _store = new();
    private readonly FakeAlternativeSlotFinder _alternativeFinder = new();
    private readonly FakeIdempotencyStore _idempotencyStore = new();
    private readonly FakeLockoutStore _lockoutStore = new();
    private readonly FakeSettingsService _settingsService = new(DefaultSettings);
    private readonly FakeTimeZoneValidator _timeZoneValidator = new(CairoTz);
    private readonly FakeReferenceCodeGenerator _referenceCodeGenerator = new();
    private readonly FakeNotificationQueue _notificationQueue = new();
    private readonly FakeTimeProvider _timeProvider = new(new DateTimeOffset(FixedUtcNow));
    private readonly MawidFlowOptions _options = new();

    private PublicBookingService CreateSut() =>
        new(
            _store,
            _alternativeFinder,
            _idempotencyStore,
            _lockoutStore,
            _settingsService,
            _timeZoneValidator,
            _referenceCodeGenerator,
            _notificationQueue,
            _timeProvider,
            _options);

    private static CreatePublicBookingRequest ValidCreateRequest(string locale = "en") =>
        new(
            ServiceId: Guid.CreateVersion7(),
            ProviderId: Guid.CreateVersion7(),
            StartUtc: SlotStartUtc,
            FullName: "  Ahmed Hassan  ",
            PhoneCountryCode: "+20",
            PhoneNational: "01001234567",
            Email: "  ahmed@example.com  ",
            PreferredLocale: locale);

    private static PublicBookingCommitResult SuccessCommit(string refCode = "MWF-2026-1001", Guid? emailId = null) =>
        new(
            ReferenceCode: refCode,
            Status: AppointmentStatus.Pending,
            StartUtc: SlotStartUtc,
            EndUtc: SlotEndUtc,
            ServiceNameAr: "كشف عام",
            ServiceNameEn: "General Consultation",
            ProviderNameAr: "د. سارة",
            ProviderNameEn: "Dr. Sara",
            Price: 350m,
            EmailNotificationId: emailId);

    [Fact]
    public async Task CreateAsync_WhenIdempotentHit_ReturnsCachedResponseWithoutStoreOrNotifications()
    {
        var cached = new CreatePublicBookingResponse(
            "MWF-2026-0001",
            AppointmentStatus.Pending,
            SlotStartUtc,
            SlotEndUtc,
            "كشف عام",
            "General Consultation",
            "د. سارة",
            "Dr. Sara",
            350m,
            "EGP",
            "Africa/Cairo",
            "https://wa.me/201099998888?text=cached");
        _idempotencyStore.Set("idem-hit-1", cached);

        var sut = CreateSut();
        var result = await sut.CreateAsync(ValidCreateRequest(), "idem-hit-1");

        Assert.Equal(cached, result);
        Assert.Equal(0, _store.CreateAttemptCount);
        Assert.Empty(_notificationQueue.EnqueuedIds);
    }

    [Fact]
    public async Task CreateAsync_WhenIdempotencyKeyExceeds128Chars_Throws400ValidationFailed()
    {
        var sut = CreateSut();
        var tooLongKey = new string('k', 129);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            sut.CreateAsync(ValidCreateRequest(), tooLongKey));

        Assert.Equal(400, ex.Error.Status);
        Assert.Equal("validation-failed", ex.Error.Code);
        Assert.Equal(0, _store.CreateAttemptCount);
    }

    [Fact]
    public async Task CreateAsync_WhenStartUtcKindUnspecified_Throws422SlotUnavailable()
    {
        var sut = CreateSut();
        var request = ValidCreateRequest() with
        {
            StartUtc = new DateTime(2026, 6, 2, 10, 0, 0, DateTimeKind.Unspecified)
        };

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            sut.CreateAsync(request, "idem-unspecified"));

        Assert.Equal(422, ex.Error.Status);
        Assert.Equal("slot-unavailable", ex.Error.Code);
        Assert.Equal(0, _store.CreateAttemptCount);
    }

    [Fact]
    public async Task CreateAsync_WhenStartUtcKindLocal_ConvertsToUtcAndOmitsEmailQueueWhenNullEmail()
    {
        var localStart = SlotStartUtc.ToLocalTime();
        Assert.Equal(DateTimeKind.Local, localStart.Kind);
        _referenceCodeGenerator.Enqueue("MWF-2026-2222");
        _store.EnqueueCreateSuccess(SuccessCommit("MWF-2026-2222", emailId: null));

        var sut = CreateSut();
        var response = await sut.CreateAsync(
            ValidCreateRequest(locale: "en") with { StartUtc = localStart, Email = null },
            idempotencyKey: null);

        Assert.Equal("MWF-2026-2222", response.ReferenceCode);
        var attempt = Assert.Single(_store.CapturedAttemptInputs);
        Assert.Equal(DateTimeKind.Utc, attempt.StartUtc.Kind);
        Assert.Equal(SlotStartUtc, attempt.StartUtc);
        Assert.Equal("/manage/MWF-2026-2222", attempt.ManageUrl);
        Assert.Empty(_notificationQueue.EnqueuedIds);
    }

    [Fact]
    public async Task CreateAsync_WhenReferenceCodeCollides_RetriesUpTo5AndSucceedsOnAttempt2WithNewCode()
    {
        _referenceCodeGenerator.Enqueue("MWF-2026-0001", "MWF-2026-0002");
        var emailId = Guid.CreateVersion7();
        _store.EnqueueCreateFailure(new ReferenceCodeCollisionException());
        _store.EnqueueCreateSuccess(SuccessCommit("MWF-2026-0002", emailId));

        var sut = CreateSut();
        var response = await sut.CreateAsync(ValidCreateRequest(), "idem-ref-retry");

        Assert.Equal("MWF-2026-0002", response.ReferenceCode);
        Assert.Equal(2, _store.CreateAttemptCount);
        Assert.Equal(["MWF-2026-0001", "MWF-2026-0002"], _store.CapturedAttemptInputs.Select(i => i.ReferenceCode));
        Assert.Equal([emailId], _notificationQueue.EnqueuedIds);
    }

    [Fact]
    public async Task CreateAsync_WhenReferenceCodeCollides5ConsecutiveTimes_ThrowsInvalidOperationException()
    {
        _referenceCodeGenerator.Enqueue(
            "MWF-2026-0001",
            "MWF-2026-0002",
            "MWF-2026-0003",
            "MWF-2026-0004",
            "MWF-2026-0005");
        for (var i = 0; i < 5; i++)
        {
            _store.EnqueueCreateFailure(new ReferenceCodeCollisionException());
        }

        var sut = CreateSut();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sut.CreateAsync(ValidCreateRequest(), "idem-ref-exhaust"));

        Assert.Equal(5, _store.CreateAttemptCount);
        Assert.Empty(_notificationQueue.EnqueuedIds);
        Assert.False(_idempotencyStore.TryGet("idem-ref-exhaust", out _));
    }

    [Fact]
    public async Task CreateAsync_WhenCustomerPhoneCollidesOnce_RetriesOnceWithoutConsumingRefCodeBudget()
    {
        _referenceCodeGenerator.Enqueue(
            "MWF-2026-0001",
            "MWF-2026-0002",
            "MWF-2026-0003",
            "MWF-2026-0004",
            "MWF-2026-0005");
        _store.EnqueueCreateFailure(new CustomerPhoneCollisionException());
        for (var i = 0; i < 4; i++)
        {
            _store.EnqueueCreateFailure(new ReferenceCodeCollisionException());
        }
        _store.EnqueueCreateSuccess(SuccessCommit("MWF-2026-0005"));

        var sut = CreateSut();
        var response = await sut.CreateAsync(ValidCreateRequest(), "idem-cust-once");

        Assert.Equal("MWF-2026-0005", response.ReferenceCode);
        Assert.Equal(6, _store.CreateAttemptCount);
    }

    [Fact]
    public async Task CreateAsync_WhenCustomerPhoneCollidesTwice_ThrowsConcurrencyConflictException()
    {
        _referenceCodeGenerator.Enqueue("MWF-2026-0001");
        _store.EnqueueCreateFailure(new CustomerPhoneCollisionException());
        _store.EnqueueCreateFailure(new CustomerPhoneCollisionException());

        var sut = CreateSut();

        await Assert.ThrowsAsync<ConcurrencyConflictException>(() =>
            sut.CreateAsync(ValidCreateRequest(), "idem-cust-twice"));

        Assert.Equal(2, _store.CreateAttemptCount);
        Assert.Empty(_notificationQueue.EnqueuedIds);
    }

    [Fact]
    public async Task CreateAsync_WhenSlotConflict_Returns409WithOrderedAlternativesAndDoesNotNotifyOrCache()
    {
        var expectedAlternatives = new List<SlotAlternative>
        {
            new(Guid.CreateVersion7(), "د. سارة", "Dr. Sara", SlotStartUtc.AddMinutes(-15), SlotEndUtc.AddMinutes(-15)),
            new(Guid.CreateVersion7(), "د. عمر", "Dr. Omar", SlotStartUtc, SlotEndUtc)
        };
        _alternativeFinder.ResultToReturn = expectedAlternatives;
        _referenceCodeGenerator.Enqueue("MWF-2026-0001");
        _store.EnqueueCreateFailure(new SlotConflictException());

        var sut = CreateSut();
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            sut.CreateAsync(ValidCreateRequest(), "idem-conflict"));

        Assert.Equal(409, ex.Error.Status);
        Assert.Equal("slot-conflict", ex.Error.Code);
        Assert.NotNull(ex.Error.Extensions);
        Assert.Equal(expectedAlternatives, ex.Error.Extensions["alternatives"]);
        Assert.Equal(1, _alternativeFinder.CallCount);
        Assert.Empty(_notificationQueue.EnqueuedIds);
        Assert.False(_idempotencyStore.TryGet("idem-conflict", out _));
    }

    [Fact]
    public async Task CreateAsync_WhenSuccessful_EnqueuesEmailCachesIdempotencyAndBuildsClinicWhatsAppUrl()
    {
        _options.PublicBaseUrl = "https://clinic.example.com/";
        var emailId = Guid.CreateVersion7();
        _referenceCodeGenerator.Enqueue("MWF-2026-7777");
        _store.EnqueueCreateSuccess(SuccessCommit("MWF-2026-7777", emailId));

        var sut = CreateSut();
        var response = await sut.CreateAsync(ValidCreateRequest(locale: "ar"), "idem-success");

        Assert.Equal("MWF-2026-7777", response.ReferenceCode);
        Assert.Equal([emailId], _notificationQueue.EnqueuedIds);

        var attempt = Assert.Single(_store.CapturedAttemptInputs);
        Assert.Equal("https://clinic.example.com/manage/MWF-2026-7777", attempt.ManageUrl);
        Assert.Equal("+201001234567", attempt.CustomerPhoneNormalized);
        Assert.Equal("Ahmed Hassan", attempt.CustomerFullName);
        Assert.Equal("ahmed@example.com", attempt.CustomerEmail);

        Assert.True(_idempotencyStore.TryGet("idem-success", out var cached));
        Assert.Equal(response, cached);

        Assert.StartsWith("https://wa.me/201099998888?text=", response.WhatsAppUrl, StringComparison.Ordinal);
        var decodedText = Uri.UnescapeDataString(response.WhatsAppUrl.Split("?text=")[1]);
        Assert.Contains("MWF-2026-7777", decodedText, StringComparison.Ordinal);
        Assert.Contains("كشف عام", decodedText, StringComparison.Ordinal);
        Assert.Contains("د. سارة", decodedText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LookupAsync_UnknownCodeVsWrongLast4_ThrowIdentical404AndRecordFailure()
    {
        var sut = CreateSut();

        // 1. Unknown reference code
        _store.LookupResult = null;
        var unknownEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.LookupAsync(new LookupPublicBookingRequest(" mwf-2026-9999 ", "1234")));

        // 2. Existing code with wrong last 4
        _store.LookupResult = new PublicBookingLookupRecord(
            "MWF-2026-1001",
            AppointmentStatus.Confirmed,
            SlotStartUtc,
            SlotEndUtc,
            "كشف عام",
            "General Consultation",
            "د. سارة",
            "Dr. Sara",
            350m,
            "+201001234567");
        var mismatchEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.LookupAsync(new LookupPublicBookingRequest("mwf-2026-1001", "9999")));

        Assert.Equal(404, unknownEx.Error.Status);
        Assert.Equal("not-found", unknownEx.Error.Code);
        Assert.Equal(unknownEx.Error, mismatchEx.Error);
        Assert.Same(unknownEx.Error, mismatchEx.Error);
        Assert.Equal(["MWF-2026-9999", "MWF-2026-1001"], _lockoutStore.RecordedFailures);
    }

    [Fact]
    public async Task LookupAsync_WhenLockedOut_ThrowsRateLimitedExceptionWithoutCallingStore()
    {
        _lockoutStore.Lockouts["MWF-2026-1001"] = TimeSpan.FromMinutes(12).Add(TimeSpan.FromSeconds(1));

        var sut = CreateSut();
        var ex = await Assert.ThrowsAsync<RateLimitedException>(() =>
            sut.LookupAsync(new LookupPublicBookingRequest("mwf-2026-1001", "4567")));

        Assert.Equal(429, ex.Error.Status);
        Assert.Equal(721, ex.RetryAfterSeconds);
        Assert.Equal(0, _store.LookupCallCount);
    }

    [Fact]
    public async Task LookupAsync_WhenValid_ResetsLockoutAndComputesMaskAndCanCancel()
    {
        _store.LookupResult = new PublicBookingLookupRecord(
            "MWF-2026-1001",
            AppointmentStatus.Confirmed,
            SlotStartUtc,
            SlotEndUtc,
            "كشف عام",
            "General Consultation",
            "د. سارة",
            "Dr. Sara",
            350m,
            "+201001234567");

        var sut = CreateSut();
        var result = await sut.LookupAsync(new LookupPublicBookingRequest(" mwf-2026-1001 ", "4567"));

        Assert.Equal("MWF-2026-1001", result.ReferenceCode);
        Assert.Equal("***4567", result.MaskedPhone);
        Assert.Equal(SlotStartUtc.AddHours(-12), result.CancelDeadlineUtc);
        Assert.True(result.CanCancel);
        Assert.Equal(["MWF-2026-1001"], _lockoutStore.ResetCodes);
    }

    [Fact]
    public async Task LookupAsync_WhenCutoffPassedOrCancelled_ReturnsCanCancelFalse()
    {
        // SlotStartUtc = 2026-06-02 10:00Z, cutoff = 12h => deadline = 2026-06-01 22:00Z
        var afterDeadlineClock = new FakeTimeProvider(new DateTimeOffset(SlotStartUtc.AddHours(-11), TimeSpan.Zero));
        var sutAfterCutoff = new PublicBookingService(
            _store,
            _alternativeFinder,
            _idempotencyStore,
            _lockoutStore,
            _settingsService,
            _timeZoneValidator,
            _referenceCodeGenerator,
            _notificationQueue,
            afterDeadlineClock,
            _options);

        _store.LookupResult = new PublicBookingLookupRecord(
            "MWF-2026-1001",
            AppointmentStatus.Confirmed,
            SlotStartUtc,
            SlotEndUtc,
            "كشف عام",
            "General Consultation",
            "د. سارة",
            "Dr. Sara",
            350m,
            "+201001234567");

        var afterCutoffResult = await sutAfterCutoff.LookupAsync(new LookupPublicBookingRequest("MWF-2026-1001", "4567"));
        Assert.False(afterCutoffResult.CanCancel);

        _store.LookupResult = _store.LookupResult with { Status = AppointmentStatus.Cancelled };
        var cancelledResult = await CreateSut().LookupAsync(new LookupPublicBookingRequest("MWF-2026-1001", "4567"));
        Assert.False(cancelledResult.CanCancel);
    }

    [Fact]
    public async Task CancelAsync_WhenLockedOut_ThrowsRateLimitedExceptionWithoutCallingStore()
    {
        _lockoutStore.Lockouts["MWF-2026-1001"] = TimeSpan.FromSeconds(45);

        var sut = CreateSut();
        var ex = await Assert.ThrowsAsync<RateLimitedException>(() =>
            sut.CancelAsync("mwf-2026-1001", new CancelPublicBookingRequest("4567", "No longer needed")));

        Assert.Equal(429, ex.Error.Status);
        Assert.Equal(45, ex.RetryAfterSeconds);
        Assert.Equal(0, _store.CancelCallCount);
    }

    [Fact]
    public async Task CancelAsync_WhenMissingOrWrongLast4_ThrowsIdentical404ToLookupAndRecordsFailure()
    {
        _store.LookupResult = null;
        _store.CancelResult = null;

        var sut = CreateSut();
        var lookupEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.LookupAsync(new LookupPublicBookingRequest("MWF-2026-9999", "0000")));
        var cancelEx = await Assert.ThrowsAsync<DomainException>(() =>
            sut.CancelAsync("mwf-2026-1001", new CancelPublicBookingRequest("9999", null)));

        Assert.Equal(404, cancelEx.Error.Status);
        Assert.Same(lookupEx.Error, cancelEx.Error);
        Assert.Equal(["MWF-2026-9999", "MWF-2026-1001"], _lockoutStore.RecordedFailures);
        Assert.Empty(_notificationQueue.EnqueuedIds);
    }

    [Fact]
    public async Task CancelAsync_WhenSuccess_ResetsLockoutAndEnqueuesCancelledEmailPostCommit()
    {
        var emailId = Guid.CreateVersion7();
        _store.CancelResult = new PublicCancelCommitResult(
            "MWF-2026-1001",
            AppointmentStatus.Cancelled,
            FixedUtcNow,
            emailId);

        var sut = CreateSut();
        var result = await sut.CancelAsync(
            " mwf-2026-1001 ",
            new CancelPublicBookingRequest("4567", "Schedule changed"));

        Assert.Equal("MWF-2026-1001", result.ReferenceCode);
        Assert.Equal(AppointmentStatus.Cancelled, result.Status);
        Assert.Equal(FixedUtcNow, result.CancelledAtUtc);
        Assert.Equal(["MWF-2026-1001"], _lockoutStore.ResetCodes);
        Assert.Equal([emailId], _notificationQueue.EnqueuedIds);
    }

    private sealed class FakePublicBookingStore : IPublicBookingStore
    {
        private readonly Queue<Func<PublicBookingCommitResult>> _createOutcomes = new();

        public int CreateAttemptCount { get; private set; }
        public int LookupCallCount { get; private set; }
        public int CancelCallCount { get; private set; }
        public List<PublicBookingAttemptInput> CapturedAttemptInputs { get; } = [];
        public PublicBookingLookupRecord? LookupResult { get; set; }
        public PublicCancelCommitResult? CancelResult { get; set; }

        public void EnqueueCreateFailure(Exception ex) => _createOutcomes.Enqueue(() => throw ex);
        public void EnqueueCreateSuccess(PublicBookingCommitResult result) => _createOutcomes.Enqueue(() => result);

        public Task<PublicBookingCommitResult> CreatePublicBookingAttemptAsync(
            PublicBookingAttemptInput input,
            CancellationToken ct = default)
        {
            CreateAttemptCount++;
            CapturedAttemptInputs.Add(input);
            return Task.FromResult(_createOutcomes.Dequeue()());
        }

        public Task<PublicBookingLookupRecord?> FindForLookupAsync(
            string normalizedReferenceCode,
            CancellationToken ct = default)
        {
            LookupCallCount++;
            return Task.FromResult(LookupResult);
        }

        public Task<PublicCancelCommitResult?> CancelPublicBookingAsync(
            PublicCancelCommand command,
            CancellationToken ct = default)
        {
            CancelCallCount++;
            return Task.FromResult(CancelResult);
        }
    }

    private sealed class FakeAlternativeSlotFinder : IAlternativeSlotFinder
    {
        public int CallCount { get; private set; }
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
            CallCount++;
            return Task.FromResult(ResultToReturn);
        }
    }

    private sealed class FakeIdempotencyStore : IBookingIdempotencyStore
    {
        private readonly Dictionary<string, CreatePublicBookingResponse> _entries = new(StringComparer.Ordinal);

        public bool TryGet(string key, out CreatePublicBookingResponse? response) =>
            _entries.TryGetValue(key, out response);

        public void Set(string key, CreatePublicBookingResponse response) =>
            _entries[key] = response;

        public void Clear() => _entries.Clear();
    }

    private sealed class FakeLockoutStore : IManageLookupLockoutStore
    {
        public Dictionary<string, TimeSpan> Lockouts { get; } = new(StringComparer.Ordinal);
        public List<string> RecordedFailures { get; } = [];
        public List<string> ResetCodes { get; } = [];

        public bool TryGetLockoutRemaining(string normalizedReferenceCode, out TimeSpan remaining) =>
            Lockouts.TryGetValue(normalizedReferenceCode, out remaining);

        public void RecordFailure(string normalizedReferenceCode) =>
            RecordedFailures.Add(normalizedReferenceCode);

        public void Reset(string normalizedReferenceCode)
        {
            Lockouts.Remove(normalizedReferenceCode);
            ResetCodes.Add(normalizedReferenceCode);
        }

        public void Clear() => Lockouts.Clear();
    }

    private sealed class FakeSettingsService(BusinessSettingsSnapshot snapshot) : IBusinessSettingsService
    {
        public Task<BusinessSettingsSnapshot> GetCurrentAsync(CancellationToken ct = default) =>
            Task.FromResult(snapshot);

        public Task<PublicSettingsResponse> GetPublicAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<AdminSettingsResponse> GetAdminAsync(CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<AdminSettingsResponse> UpdateAsync(UpdateBusinessSettingsRequest request, CancellationToken ct = default) =>
            throw new NotSupportedException();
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

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
