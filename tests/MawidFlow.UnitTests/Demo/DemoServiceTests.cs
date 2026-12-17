using FluentValidation;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Demo;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Demo;

public sealed class DemoServiceTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("Africa/Cairo", DemoProfile.Cairo)]
    [InlineData("Asia/Riyadh", DemoProfile.Riyadh)]
    public async Task GetStatusAsync_MapsTimeZoneToProfile_AndReturnsInMemoryLastResetAtUtc(
        string timeZoneId,
        DemoProfile expectedProfile)
    {
        var time = new FakeTimeProvider(FixedUtcNow);
        var settings = new FakeBusinessSettingsService(timeZoneId);
        var resetState = new InMemoryDemoResetState();
        var sut = CreateSut(time: time, settings: settings, resetState: resetState);

        var before = await sut.GetStatusAsync(CancellationToken.None);

        Assert.True(before.Enabled);
        Assert.Equal(expectedProfile, before.Profile);
        Assert.Null(before.LastResetAtUtc);

        var resetInstant = FixedUtcNow.AddMinutes(5);
        resetState.RecordReset(resetInstant);

        var after = await sut.GetStatusAsync(CancellationToken.None);
        Assert.Equal(expectedProfile, after.Profile);
        Assert.Equal(resetInstant, after.LastResetAtUtc);
    }

    [Theory]
    [InlineData(DemoPersona.Admin, "01900001-0000-7000-8000-000000000001")]
    [InlineData(DemoPersona.Receptionist, "01900001-0000-7000-8000-000000000002")]
    [InlineData(DemoPersona.DrSara, "01900001-0000-7000-8000-000000000003")]
    public async Task LoginPersonaAsync_DelegatesToIssueSessionForUserAsync_WithDeterministicPersonaId(
        DemoPersona persona,
        string expectedGuid)
    {
        var auth = new FakeAuthService();
        var sut = CreateSut(auth: auth);

        var session = await sut.LoginPersonaAsync(new DemoLoginRequest(persona), "203.0.113.10", CancellationToken.None);

        Assert.Equal(Guid.Parse(expectedGuid), auth.LastUserId);
        Assert.Equal(DemoIds.GetPersonaUserId(persona), auth.LastUserId);
        Assert.Equal("203.0.113.10", auth.LastClientIp);
        Assert.Equal(Guid.Parse(expectedGuid), session.Response.User.Id);
    }

    [Fact]
    public async Task ResetAsync_SeedsProfile_ClearsAllThreeCaches_AndRecordsLastResetAtUtc()
    {
        var events = new List<string>();
        var time = new FakeTimeProvider(FixedUtcNow);
        var seeder = new FakeDemoSeeder(events);
        var settingsCache = new FakeBusinessSettingsCache(events);
        var idempotencyStore = new FakeBookingIdempotencyStore(events);
        var lockoutStore = new FakeManageLookupLockoutStore(events);
        var resetState = new InMemoryDemoResetState();

        var sut = CreateSut(
            time: time,
            seeder: seeder,
            settingsCache: settingsCache,
            idempotencyStore: idempotencyStore,
            lockoutStore: lockoutStore,
            resetState: resetState);

        var response = await sut.ResetAsync(new DemoResetRequest(DemoProfile.Riyadh), CancellationToken.None);

        Assert.Equal(DemoProfile.Riyadh, response.Profile);
        Assert.Equal(FixedUtcNow, response.LastResetAtUtc);
        Assert.Equal(FixedUtcNow, resetState.LastResetAtUtc);
        Assert.Equal(1, seeder.ResetCalls);
        Assert.Equal(DemoProfile.Riyadh, seeder.LastProfile);
        Assert.Equal(
            ["seed:Riyadh", "cache:evict", "idempotency:clear", "lockout:clear"],
            events);
    }

    [Fact]
    public async Task ResetAsync_WithinCooldown_ThrowsRateLimitedException_WithRemainingRetryAfterSeconds()
    {
        var time = new FakeTimeProvider(FixedUtcNow);
        var sut = CreateSut(time: time);

        await sut.ResetAsync(new DemoResetRequest(DemoProfile.Cairo), CancellationToken.None);

        time.Advance(TimeSpan.FromSeconds(25));
        var ex = await Assert.ThrowsAsync<RateLimitedException>(() =>
            sut.ResetAsync(new DemoResetRequest(DemoProfile.Riyadh), CancellationToken.None));

        Assert.Equal(35, ex.RetryAfterSeconds);

        time.Advance(TimeSpan.FromSeconds(35));
        var third = await sut.ResetAsync(new DemoResetRequest(DemoProfile.Riyadh), CancellationToken.None);
        Assert.Equal(DemoProfile.Riyadh, third.Profile);
        Assert.Equal(FixedUtcNow.AddSeconds(60), third.LastResetAtUtc);
    }

    [Fact]
    public async Task ResetAsync_ConcurrentCalls_SerializesAndRejectsSecondWith429()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var seeder = new GatedDemoSeeder(entered, gate);
        var sut = CreateSut(seeder: seeder);

        var firstTask = Task.Run(() => sut.ResetAsync(new DemoResetRequest(DemoProfile.Cairo), CancellationToken.None));
        await entered.Task;

        var secondTask = Task.Run(() => sut.ResetAsync(new DemoResetRequest(DemoProfile.Riyadh), CancellationToken.None));

        gate.SetResult();

        var firstResult = await firstTask;
        Assert.Equal(DemoProfile.Cairo, firstResult.Profile);

        var ex = await Assert.ThrowsAsync<RateLimitedException>(() => secondTask);
        Assert.Equal(60, ex.RetryAfterSeconds);
        Assert.Equal(1, seeder.ResetCalls);
    }

    [Fact]
    public async Task ResetCurrentProfileInternalAsync_DerivesCurrentProfile_AndBypassesPublicCooldown()
    {
        var time = new FakeTimeProvider(FixedUtcNow);
        var settings = new FakeBusinessSettingsService("Asia/Riyadh");
        var resetState = new InMemoryDemoResetState();
        var sut = CreateSut(time: time, settings: settings, resetState: resetState);

        await sut.ResetAsync(new DemoResetRequest(DemoProfile.Riyadh), CancellationToken.None);

        time.Advance(TimeSpan.FromSeconds(5));
        var internalResult = await sut.ResetCurrentProfileInternalAsync(CancellationToken.None);

        Assert.Equal(DemoProfile.Riyadh, internalResult.Profile);
        Assert.Equal(FixedUtcNow.AddSeconds(5), internalResult.LastResetAtUtc);
        Assert.Equal(FixedUtcNow.AddSeconds(5), resetState.LastResetAtUtc);
    }

    [Fact]
    public void Validators_RejectOutOfRangeEnumValues_WithStableErrorKeys()
    {
        var loginValidator = new DemoLoginRequestValidator();
        var loginResult = loginValidator.Validate(new DemoLoginRequest((DemoPersona)99));
        Assert.False(loginResult.IsValid);
        Assert.Contains(loginResult.Errors, e => e.ErrorCode == "PERSONA_INVALID" && e.ErrorMessage == "PERSONA_INVALID");

        var resetValidator = new DemoResetRequestValidator();
        var resetResult = resetValidator.Validate(new DemoResetRequest((DemoProfile)99));
        Assert.False(resetResult.IsValid);
        Assert.Contains(resetResult.Errors, e => e.ErrorCode == "PROFILE_INVALID" && e.ErrorMessage == "PROFILE_INVALID");
    }

    [Fact]
    public async Task AuthService_IssueSessionForUserAsync_RejectsInactiveAndUnlinkedProvider()
    {
        var time = new FakeTimeProvider(FixedUtcNow);
        var accounts = new FakeStaffAccountService();
        var refreshTokens = new FakeRefreshTokenStore();
        var jwt = new FakeJwtTokenGenerator(time);
        var authService = new AuthService(accounts, refreshTokens, jwt, time, new MawidFlowOptions());

        var inactiveId = Guid.CreateVersion7();
        accounts.Add(new StaffAccount(inactiveId, "Inactive", StaffRoles.Admin, IsActive: false));
        var inactiveEx = await Assert.ThrowsAsync<DomainException>(() =>
            authService.IssueSessionForUserAsync(inactiveId, "127.0.0.1", CancellationToken.None));
        Assert.Equal(AuthErrors.InvalidCredentials, inactiveEx.Error);

        var unlinkedProviderUserId = Guid.CreateVersion7();
        accounts.Add(new StaffAccount(unlinkedProviderUserId, "Unlinked", StaffRoles.Provider, IsActive: true));
        var unlinkedEx = await Assert.ThrowsAsync<DomainException>(() =>
            authService.IssueSessionForUserAsync(unlinkedProviderUserId, "127.0.0.1", CancellationToken.None));
        Assert.Equal(AuthErrors.ProviderNotLinked, unlinkedEx.Error);

        accounts.Add(
            new StaffAccount(DemoIds.DrSaraUserId, "Dr. Sara Al-Mansour", StaffRoles.Provider, IsActive: true),
            DemoIds.DrSaraProviderId);
        var session = await authService.IssueSessionForUserAsync(DemoIds.DrSaraUserId, "127.0.0.1", CancellationToken.None);
        Assert.Equal(DemoIds.DrSaraUserId, session.Response.User.Id);
        Assert.Equal(StaffRoles.Provider, session.Response.User.Role);
        Assert.Equal(DemoIds.DrSaraProviderId, session.Response.User.ProviderId);
    }

    private static DemoService CreateSut(
        FakeTimeProvider? time = null,
        FakeAuthService? auth = null,
        FakeBusinessSettingsService? settings = null,
        FakeBusinessSettingsCache? settingsCache = null,
        FakeBookingIdempotencyStore? idempotencyStore = null,
        FakeManageLookupLockoutStore? lockoutStore = null,
        IDemoSeeder? seeder = null,
        InMemoryDemoResetState? resetState = null)
    {
        var options = new MawidFlowOptions
        {
            Demo = new DemoOptions { Enabled = true, ResetCooldownSeconds = 60 }
        };
        return new DemoService(
            auth ?? new FakeAuthService(),
            settings ?? new FakeBusinessSettingsService("Africa/Cairo"),
            settingsCache ?? new FakeBusinessSettingsCache([]),
            idempotencyStore ?? new FakeBookingIdempotencyStore([]),
            lockoutStore ?? new FakeManageLookupLockoutStore([]),
            seeder ?? new FakeDemoSeeder([]),
            resetState ?? new InMemoryDemoResetState(),
            time ?? new FakeTimeProvider(FixedUtcNow),
            options);
    }

    private sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;
        public override DateTimeOffset GetUtcNow() => _utcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class InMemoryDemoResetState : IDemoResetState
    {
        private readonly SemaphoreSlim _semaphore = new(1, 1);
        public DateTime? LastResetAtUtc { get; private set; }

        public async Task<IDisposable> AcquireLockAsync(CancellationToken ct = default)
        {
            await _semaphore.WaitAsync(ct);
            return new Releaser(_semaphore);
        }

        public void RecordReset(DateTime resetAtUtc) => LastResetAtUtc = resetAtUtc;

        private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
        {
            private int _disposed;
            public void Dispose()
            {
                if (Interlocked.Exchange(ref _disposed, 1) == 0)
                {
                    semaphore.Release();
                }
            }
        }
    }

    private sealed class FakeBusinessSettingsService(string timeZoneId) : IBusinessSettingsService
    {
        public Task<BusinessSettingsSnapshot> GetCurrentAsync(CancellationToken ct = default) =>
            Task.FromResult(new BusinessSettingsSnapshot(
                "عيادة",
                "Clinic",
                null,
                "#0F766E",
                timeZoneId,
                "ar",
                "EGP",
                "+201000000000",
                24,
                TerminologyPreset.DoctorPatient,
                1,
                FixedUtcNow));

        public Task<PublicSettingsResponse> GetPublicAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AdminSettingsResponse> GetAdminAsync(CancellationToken ct = default) => throw new NotImplementedException();
        public Task<AdminSettingsResponse> UpdateAsync(UpdateBusinessSettingsRequest request, CancellationToken ct = default) => throw new NotImplementedException();
    }

    private sealed class FakeDemoSeeder(List<string> events) : IDemoSeeder
    {
        public int ResetCalls { get; private set; }
        public DemoProfile? LastProfile { get; private set; }

        public Task ResetAsync(DemoProfile profile, CancellationToken ct = default)
        {
            ResetCalls++;
            LastProfile = profile;
            events.Add($"seed:{profile}");
            return Task.CompletedTask;
        }

        public Task<bool> SeedIfEmptyAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class GatedDemoSeeder(TaskCompletionSource entered, TaskCompletionSource gate) : IDemoSeeder
    {
        public int ResetCalls { get; private set; }

        public async Task ResetAsync(DemoProfile profile, CancellationToken ct = default)
        {
            ResetCalls++;
            entered.TrySetResult();
            await gate.Task;
        }

        public Task<bool> SeedIfEmptyAsync(CancellationToken ct = default) => Task.FromResult(false);
    }

    private sealed class FakeBusinessSettingsCache(List<string> events) : IBusinessSettingsCache
    {
        public bool TryGet(out BusinessSettingsSnapshot settings)
        {
            settings = default!;
            return false;
        }

        public void Set(BusinessSettingsSnapshot settings) { }
        public void Evict() => events.Add("cache:evict");
    }

    private sealed class FakeBookingIdempotencyStore(List<string> events) : IBookingIdempotencyStore
    {
        public bool TryGet(string key, out CreatePublicBookingResponse? response)
        {
            response = null;
            return false;
        }

        public void Set(string key, CreatePublicBookingResponse response) { }
        public void Clear() => events.Add("idempotency:clear");
    }

    private sealed class FakeManageLookupLockoutStore(List<string> events) : IManageLookupLockoutStore
    {
        public bool TryGetLockoutRemaining(string normalizedReferenceCode, out TimeSpan remaining)
        {
            remaining = TimeSpan.Zero;
            return false;
        }

        public void RecordFailure(string normalizedReferenceCode) { }
        public void Reset(string normalizedReferenceCode) { }
        public void Clear() => events.Add("lockout:clear");
    }

    private sealed class FakeAuthService : IAuthService
    {
        public Guid? LastUserId { get; private set; }
        public string? LastClientIp { get; private set; }

        public Task<AuthSession> LoginAsync(LoginRequest request, string? clientIp, CancellationToken ct) =>
            throw new NotImplementedException();

        public Task<AuthSession> IssueSessionForUserAsync(Guid userId, string? clientIp, CancellationToken ct)
        {
            LastUserId = userId;
            LastClientIp = clientIp;
            var user = new AuthUserResponse(userId, "Demo User", StaffRoles.Admin, null);
            return Task.FromResult(new AuthSession(
                new AuthResponse($"jwt-{userId}", FixedUtcNow.AddMinutes(15), user),
                "raw-refresh",
                FixedUtcNow.AddDays(7)));
        }

        public Task<AuthSession> RefreshAsync(string? refreshToken, string? clientIp, CancellationToken ct) =>
            throw new NotImplementedException();

        public Task LogoutAsync(string? refreshToken, CancellationToken ct) =>
            throw new NotImplementedException();
    }

    private sealed class FakeStaffAccountService : IStaffAccountService
    {
        private readonly Dictionary<Guid, (StaffAccount Account, Guid? ProviderId)> _byId = [];

        public void Add(StaffAccount account, Guid? providerId = null) =>
            _byId[account.UserId] = (account, providerId);

        public Task<StaffAccount?> VerifyPasswordAsync(string email, string password, CancellationToken ct) =>
            Task.FromResult<StaffAccount?>(null);

        public Task<StaffAccount?> FindByIdAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(_byId.TryGetValue(userId, out var entry) ? entry.Account : null);

        public Task<Guid?> FindActiveProviderIdAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(_byId.TryGetValue(userId, out var entry) ? entry.ProviderId : null);
    }

    private sealed class FakeRefreshTokenStore : IRefreshTokenStore
    {
        public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken ct) => Task.FromResult<RefreshToken?>(null);
        public Task AddAsync(RefreshToken token, CancellationToken ct) => Task.CompletedTask;
        public Task<bool> TryRotateAsync(Guid currentTokenId, RefreshToken replacement, DateTime nowUtc, CancellationToken ct) => Task.FromResult(false);
        public Task RevokeAsync(Guid tokenId, DateTime nowUtc, CancellationToken ct) => Task.CompletedTask;
        public Task RevokeFamilyAsync(Guid userId, Guid familyId, DateTime nowUtc, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class FakeJwtTokenGenerator(TimeProvider time) : IJwtTokenGenerator
    {
        public AccessToken Generate(StaffAccount account, Guid? providerId) =>
            new($"jwt-{account.UserId}", time.GetUtcNow().UtcDateTime.AddMinutes(15));
    }
}
