using MawidFlow.Domain.Entities;

namespace MawidFlow.Application.Identity;

/// <summary>
/// Persistence-backed staff account verification and lookup port.
/// </summary>
public interface IStaffAccountService
{
    Task<StaffAccount?> VerifyPasswordAsync(string email, string password, CancellationToken ct);
    Task<StaffAccount?> FindByIdAsync(Guid userId, CancellationToken ct);
    Task<Guid?> FindActiveProviderIdAsync(Guid userId, CancellationToken ct);
}

/// <summary>
/// Refresh-token persistence and atomic rotation port.
/// </summary>
public interface IRefreshTokenStore
{
    Task<RefreshToken?> FindByHashAsync(string tokenHash, CancellationToken ct);
    Task AddAsync(RefreshToken token, CancellationToken ct);
    Task<bool> TryRotateAsync(Guid currentTokenId, RefreshToken replacement, DateTime nowUtc, CancellationToken ct);
    Task RevokeAsync(Guid tokenId, DateTime nowUtc, CancellationToken ct);
    Task RevokeFamilyAsync(Guid userId, Guid familyId, DateTime nowUtc, CancellationToken ct);
}

/// <summary>
/// Generates signed JWT access tokens for authenticated staff accounts.
/// </summary>
public interface IJwtTokenGenerator
{
    AccessToken Generate(StaffAccount account, Guid? providerId);
}

/// <summary>
/// Staff authentication use-case service (login, refresh rotation, logout).
/// </summary>
public interface IAuthService
{
    Task<AuthSession> LoginAsync(LoginRequest request, string? clientIp, CancellationToken ct);
    Task<AuthSession> IssueSessionForUserAsync(Guid userId, string? clientIp, CancellationToken ct);
    Task<AuthSession> RefreshAsync(string? refreshToken, string? clientIp, CancellationToken ct);
    Task LogoutAsync(string? refreshToken, CancellationToken ct);
}
