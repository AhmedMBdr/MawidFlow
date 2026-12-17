using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using Xunit;

namespace MawidFlow.UnitTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class AuthServiceTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    private readonly FakeStaffAccounts _accounts = new();
    private readonly InMemoryRefreshTokenStore _refreshTokens = new();
    private readonly FakeTimeProvider _time = new(FixedUtcNow);
    private readonly FakeJwt _jwt;
    private readonly MawidFlowOptions _options = new();
    private readonly AuthService _sut;

    public AuthServiceTests()
    {
        _jwt = new FakeJwt(_time);
        _sut = new AuthService(_accounts, _refreshTokens, _jwt, _time, _options);
    }

    [Fact]
    public async Task Login_Admin_ReturnsSession_AndStoresOnlyHash()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var session = await _sut.LoginAsync(
            new LoginRequest("  admin@clinic.test  ", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        Assert.Equal($"jwt-{userId}", session.Response.AccessToken);
        Assert.Equal(FixedUtcNow.AddMinutes(15), session.Response.ExpiresAtUtc);
        Assert.Equal(userId, session.Response.User.Id);
        Assert.Equal("Clinic Admin", session.Response.User.FullName);
        Assert.Equal(StaffRoles.Admin, session.Response.User.Role);
        Assert.Null(session.Response.User.ProviderId);
        Assert.Equal(FixedUtcNow.AddDays(7), session.RefreshTokenExpiresAtUtc);

        var stored = Assert.Single(_refreshTokens.Tokens);
        Assert.Equal(userId, stored.UserId);
        Assert.Equal(RefreshTokenCrypto.Hash(session.RefreshToken), stored.TokenHash);
        Assert.NotEqual(session.RefreshToken, stored.TokenHash);
        Assert.Equal(FixedUtcNow, stored.CreatedAtUtc);
        Assert.Equal(FixedUtcNow.AddDays(7), stored.ExpiresAtUtc);
        Assert.Equal("203.0.113.7", stored.CreatedByIp);
        Assert.NotEqual(Guid.Empty, stored.FamilyId);
    }

    [Fact]
    public async Task Login_LinkedProvider_ReturnsProviderId()
    {
        var userId = Guid.CreateVersion7();
        var providerId = Guid.CreateVersion7();
        _accounts.Add(
            "dr@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Dr. Noor", StaffRoles.Provider, IsActive: true),
            providerId);

        var session = await _sut.LoginAsync(
            new LoginRequest("dr@clinic.test", "Passw0rd!"),
            "203.0.113.8",
            CancellationToken.None);

        Assert.Equal(StaffRoles.Provider, session.Response.User.Role);
        Assert.Equal(providerId, session.Response.User.ProviderId);
    }

    [Fact]
    public async Task Login_UnknownOrWrongPassword_Throws401InvalidCredentials()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "CorrectPass!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var unknownEx = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.LoginAsync(new LoginRequest("nobody@clinic.test", "Passw0rd!"), null, CancellationToken.None));
        Assert.Equal(AuthErrors.InvalidCredentials, unknownEx.Error);

        var wrongPassEx = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.LoginAsync(new LoginRequest("admin@clinic.test", "WrongPass!"), null, CancellationToken.None));
        Assert.Equal(AuthErrors.InvalidCredentials, wrongPassEx.Error);
    }

    [Fact]
    public async Task Login_DeactivatedUser_ThrowsSameErrorAsWrongPassword()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "inactive@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Inactive User", StaffRoles.Receptionist, IsActive: false));

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.LoginAsync(new LoginRequest("inactive@clinic.test", "Passw0rd!"), null, CancellationToken.None));

        Assert.Equal(AuthErrors.InvalidCredentials, ex.Error);
        Assert.Empty(_refreshTokens.Tokens);
    }

    [Fact]
    public async Task Login_UserWithoutExactlyOneRole_Throws401InvalidCredentials()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "norole@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "No Role", Role: null, IsActive: true));

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.LoginAsync(new LoginRequest("norole@clinic.test", "Passw0rd!"), null, CancellationToken.None));

        Assert.Equal(AuthErrors.InvalidCredentials, ex.Error);
        Assert.Empty(_refreshTokens.Tokens);
    }

    [Fact]
    public async Task Login_UnlinkedProvider_Throws403_AndStoresNoToken()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "unlinked@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Dr. Unlinked", StaffRoles.Provider, IsActive: true),
            activeProviderId: null);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.LoginAsync(new LoginRequest("unlinked@clinic.test", "Passw0rd!"), null, CancellationToken.None));

        Assert.Equal(403, ex.Error.Status);
        Assert.Equal("forbidden", ex.Error.Code);
        Assert.Equal("Account not linked to an active provider", ex.Error.Detail);
        Assert.Empty(_refreshTokens.Tokens);
    }

    [Fact]
    public async Task Refresh_Valid_RotatesWithinFamily()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var loginSession = await _sut.LoginAsync(
            new LoginRequest("admin@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        var oldStored = Assert.Single(_refreshTokens.Tokens);
        var refreshTime = FixedUtcNow.AddMinutes(5);
        _time.SetUtcNow(refreshTime);

        var refreshed = await _sut.RefreshAsync(loginSession.RefreshToken, "203.0.113.99", CancellationToken.None);

        Assert.Equal(2, _refreshTokens.Tokens.Count);
        var newStored = _refreshTokens.Tokens[1];

        Assert.Equal(refreshTime, oldStored.RevokedAtUtc);
        Assert.Equal(newStored.Id, oldStored.ReplacedByTokenId);
        Assert.Equal(oldStored.FamilyId, newStored.FamilyId);
        Assert.NotEqual(loginSession.RefreshToken, refreshed.RefreshToken);
        Assert.Equal(RefreshTokenCrypto.Hash(refreshed.RefreshToken), newStored.TokenHash);
        Assert.Equal(refreshTime.AddDays(7), newStored.ExpiresAtUtc);
        Assert.Equal(refreshTime.AddDays(7), refreshed.RefreshTokenExpiresAtUtc);
        Assert.Equal("203.0.113.99", newStored.CreatedByIp);
        Assert.Equal($"jwt-{userId}", refreshed.Response.AccessToken);
    }

    [Fact]
    public async Task Refresh_ReusedRevokedToken_RevokesFamily_AndThrows401RefreshTokenInvalid()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var sessionA = await _sut.LoginAsync(
            new LoginRequest("admin@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        _time.SetUtcNow(FixedUtcNow.AddMinutes(5));
        await _sut.RefreshAsync(sessionA.RefreshToken, "203.0.113.7", CancellationToken.None);

        _time.SetUtcNow(FixedUtcNow.AddMinutes(10));
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.RefreshAsync(sessionA.RefreshToken, "203.0.113.8", CancellationToken.None));

        Assert.Equal(AuthErrors.RefreshTokenInvalid, ex.Error);
        var tokenB = _refreshTokens.Tokens[1];
        Assert.NotNull(tokenB.RevokedAtUtc);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_Throws401_WithoutRevokingFamily()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var session = await _sut.LoginAsync(
            new LoginRequest("admin@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        _time.SetUtcNow(FixedUtcNow.AddDays(7)); // ExpiresAtUtc == now

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.RefreshAsync(session.RefreshToken, "203.0.113.7", CancellationToken.None));

        Assert.Equal(AuthErrors.RefreshTokenInvalid, ex.Error);
        var stored = Assert.Single(_refreshTokens.Tokens);
        Assert.Null(stored.RevokedAtUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("garbage")]
    public async Task Refresh_NullEmptyOrUnknown_Throws401(string? rawToken)
    {
        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.RefreshAsync(rawToken, "203.0.113.7", CancellationToken.None));

        Assert.Equal(AuthErrors.RefreshTokenInvalid, ex.Error);
    }

    [Fact]
    public async Task Refresh_DeactivatedUser_Throws401_AndRevokesFamily()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "staff@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Staff", StaffRoles.Receptionist, IsActive: true));

        var session = await _sut.LoginAsync(
            new LoginRequest("staff@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        _accounts.SetActive(userId, false);
        _time.SetUtcNow(FixedUtcNow.AddMinutes(5));

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.RefreshAsync(session.RefreshToken, "203.0.113.7", CancellationToken.None));

        Assert.Equal(AuthErrors.RefreshTokenInvalid, ex.Error);
        var stored = Assert.Single(_refreshTokens.Tokens);
        Assert.Equal(FixedUtcNow.AddMinutes(5), stored.RevokedAtUtc);
    }

    [Fact]
    public async Task Refresh_ProviderNoLongerLinked_Throws401_AndRevokesFamily()
    {
        var userId = Guid.CreateVersion7();
        var providerId = Guid.CreateVersion7();
        _accounts.Add(
            "dr@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Dr. Noor", StaffRoles.Provider, IsActive: true),
            providerId);

        var session = await _sut.LoginAsync(
            new LoginRequest("dr@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        _accounts.SetActiveProvider(userId, null);
        _time.SetUtcNow(FixedUtcNow.AddMinutes(5));

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.RefreshAsync(session.RefreshToken, "203.0.113.7", CancellationToken.None));

        Assert.Equal(AuthErrors.RefreshTokenInvalid, ex.Error);
        var stored = Assert.Single(_refreshTokens.Tokens);
        Assert.Equal(FixedUtcNow.AddMinutes(5), stored.RevokedAtUtc);
    }

    [Fact]
    public async Task Refresh_LostRotationRace_RevokesFamily_AndThrows401()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var session = await _sut.LoginAsync(
            new LoginRequest("admin@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        _refreshTokens.TryRotateResult = false;
        _time.SetUtcNow(FixedUtcNow.AddMinutes(5));

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.RefreshAsync(session.RefreshToken, "203.0.113.7", CancellationToken.None));

        Assert.Equal(AuthErrors.RefreshTokenInvalid, ex.Error);
        var stored = Assert.Single(_refreshTokens.Tokens);
        Assert.Equal(FixedUtcNow.AddMinutes(5), stored.RevokedAtUtc);
    }

    [Fact]
    public async Task Refresh_LostRotationRace_UsesFreshTimestampForRevokeFamily()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var session = await _sut.LoginAsync(
            new LoginRequest("admin@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        var tBeforeRotate = FixedUtcNow.AddMinutes(5);
        var tAfterRotate = tBeforeRotate.AddSeconds(2);
        _time.SetUtcNow(tBeforeRotate);
        _refreshTokens.TryRotateResult = false;
        _refreshTokens.OnTryRotate = () => _time.SetUtcNow(tAfterRotate);

        var ex = await Assert.ThrowsAsync<DomainException>(() =>
            _sut.RefreshAsync(session.RefreshToken, "203.0.113.7", CancellationToken.None));

        Assert.Equal(AuthErrors.RefreshTokenInvalid, ex.Error);
        var stored = Assert.Single(_refreshTokens.Tokens);
        Assert.Equal(tAfterRotate, stored.RevokedAtUtc);
    }

    [Fact]
    public async Task Logout_RevokesPresentedToken()
    {
        var userId = Guid.CreateVersion7();
        _accounts.Add(
            "admin@clinic.test",
            "Passw0rd!",
            new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true));

        var session = await _sut.LoginAsync(
            new LoginRequest("admin@clinic.test", "Passw0rd!"),
            "203.0.113.7",
            CancellationToken.None);

        var logoutTime = FixedUtcNow.AddMinutes(10);
        _time.SetUtcNow(logoutTime);

        await _sut.LogoutAsync(session.RefreshToken, CancellationToken.None);

        var stored = Assert.Single(_refreshTokens.Tokens);
        Assert.Equal(logoutTime, stored.RevokedAtUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("unknown-token")]
    public async Task Logout_NullOrUnknownToken_IsNoOp(string? rawToken)
    {
        await _sut.LogoutAsync(rawToken, CancellationToken.None);

        Assert.Empty(_refreshTokens.Tokens);
    }

    private sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public void SetUtcNow(DateTime utcNow) =>
            _utcNow = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc));

        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class FakeJwt(TimeProvider time) : IJwtTokenGenerator
    {
        public AccessToken Generate(StaffAccount account, Guid? providerId) =>
            new($"jwt-{account.UserId}", time.GetUtcNow().UtcDateTime.AddMinutes(15));
    }

    private sealed class FakeStaffAccounts : IStaffAccountService
    {
        private readonly Dictionary<string, (string Password, StaffAccount Account)> _byEmail =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, StaffAccount> _byId = [];
        private readonly Dictionary<Guid, Guid?> _providerByUserId = [];

        public void Add(string email, string password, StaffAccount account, Guid? activeProviderId = null)
        {
            _byEmail[email] = (password, account);
            _byId[account.UserId] = account;
            _providerByUserId[account.UserId] = activeProviderId;
        }

        public void SetActive(Guid userId, bool isActive)
        {
            var existing = _byId[userId];
            _byId[userId] = existing with { IsActive = isActive };
        }

        public void SetActiveProvider(Guid userId, Guid? providerId) =>
            _providerByUserId[userId] = providerId;

        public Task<StaffAccount?> VerifyPasswordAsync(string email, string password, CancellationToken ct)
        {
            if (_byEmail.TryGetValue(email, out var entry) && entry.Password == password)
            {
                return Task.FromResult<StaffAccount?>(_byId[entry.Account.UserId]);
            }

            return Task.FromResult<StaffAccount?>(null);
        }

        public Task<StaffAccount?> FindByIdAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(_byId.GetValueOrDefault(userId));

        public Task<Guid?> FindActiveProviderIdAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(_providerByUserId.GetValueOrDefault(userId));
    }

    private sealed class InMemoryRefreshTokenStore : IRefreshTokenStore
    {
        public List<RefreshToken> Tokens { get; } = [];
        public bool TryRotateResult { get; set; } = true;
        public Action? OnTryRotate { get; set; }

        public Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken ct) =>
            Task.FromResult(Tokens.FirstOrDefault(t => t.TokenHash == tokenHash));

        public Task AddAsync(RefreshToken token, CancellationToken ct)
        {
            Tokens.Add(token);
            return Task.CompletedTask;
        }

        public Task<bool> TryRotateAsync(Guid currentTokenId, RefreshToken replacement, DateTime nowUtc, CancellationToken ct)
        {
            OnTryRotate?.Invoke();
            if (!TryRotateResult)
            {
                return Task.FromResult(false);
            }

            var current = Tokens.FirstOrDefault(t => t.Id == currentTokenId && t.RevokedAtUtc == null);
            if (current is null)
            {
                return Task.FromResult(false);
            }

            current.RevokedAtUtc = nowUtc;
            current.ReplacedByTokenId = replacement.Id;
            Tokens.Add(replacement);
            return Task.FromResult(true);
        }

        public Task RevokeAsync(Guid tokenId, DateTime nowUtc, CancellationToken ct)
        {
            var token = Tokens.FirstOrDefault(t => t.Id == tokenId && t.RevokedAtUtc == null);
            if (token is not null)
            {
                token.RevokedAtUtc = nowUtc;
            }

            return Task.CompletedTask;
        }

        public Task RevokeFamilyAsync(Guid userId, Guid familyId, DateTime nowUtc, CancellationToken ct)
        {
            foreach (var token in Tokens.Where(t => t.UserId == userId && t.FamilyId == familyId && t.RevokedAtUtc == null))
            {
                token.RevokedAtUtc = nowUtc;
            }

            return Task.CompletedTask;
        }
    }
}
