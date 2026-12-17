using MawidFlow.Application.Common.Options;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;

namespace MawidFlow.Application.Identity;

/// <summary>
/// Orchestrates staff login, refresh-token rotation with reuse detection, and logout.
/// </summary>
public sealed class AuthService(
    IStaffAccountService accounts,
    IRefreshTokenStore refreshTokens,
    IJwtTokenGenerator jwt,
    TimeProvider time,
    MawidFlowOptions options) : IAuthService
{
    public async Task<AuthSession> LoginAsync(LoginRequest request, string? clientIp, CancellationToken ct)
    {
        var account = await accounts.VerifyPasswordAsync(request.Email.Trim(), request.Password, ct);
        return await IssueSessionForAccountAsync(account, clientIp, ct);
    }

    public async Task<AuthSession> IssueSessionForUserAsync(Guid userId, string? clientIp, CancellationToken ct)
    {
        var account = await accounts.FindByIdAsync(userId, ct);
        return await IssueSessionForAccountAsync(account, clientIp, ct);
    }

    private async Task<AuthSession> IssueSessionForAccountAsync(
        StaffAccount? account,
        string? clientIp,
        CancellationToken ct)
    {
        if (account is null || !account.IsActive || account.Role is null)
        {
            throw new DomainException(AuthErrors.InvalidCredentials);
        }

        Guid? providerId = null;
        if (account.Role == StaffRoles.Provider)
        {
            providerId = await accounts.FindActiveProviderIdAsync(account.UserId, ct);
            if (providerId is null)
            {
                throw new DomainException(AuthErrors.ProviderNotLinked);
            }
        }

        var now = time.GetUtcNow().UtcDateTime;
        var (rawToken, token) = CreateRefreshToken(account.UserId, Guid.CreateVersion7(), now, clientIp);
        await refreshTokens.AddAsync(token, ct);

        return CreateSession(account, providerId, rawToken, token.ExpiresAtUtc);
    }

    public async Task<AuthSession> RefreshAsync(string? refreshToken, string? clientIp, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken))
        {
            throw new DomainException(AuthErrors.RefreshTokenInvalid);
        }

        var token = await refreshTokens.FindByHashAsync(RefreshTokenCrypto.Hash(refreshToken), ct);
        if (token is null)
        {
            throw new DomainException(AuthErrors.RefreshTokenInvalid);
        }

        if (token.RevokedAtUtc is not null)
        {
            await refreshTokens.RevokeFamilyAsync(token.UserId, token.FamilyId, time.GetUtcNow().UtcDateTime, ct);
            throw new DomainException(AuthErrors.RefreshTokenInvalid);
        }

        if (token.ExpiresAtUtc <= time.GetUtcNow().UtcDateTime)
        {
            throw new DomainException(AuthErrors.RefreshTokenInvalid);
        }

        var account = await accounts.FindByIdAsync(token.UserId, ct);
        if (account is null || !account.IsActive || account.Role is null)
        {
            await refreshTokens.RevokeFamilyAsync(token.UserId, token.FamilyId, time.GetUtcNow().UtcDateTime, ct);
            throw new DomainException(AuthErrors.RefreshTokenInvalid);
        }

        Guid? providerId = null;
        if (account.Role == StaffRoles.Provider)
        {
            providerId = await accounts.FindActiveProviderIdAsync(account.UserId, ct);
            if (providerId is null)
            {
                await refreshTokens.RevokeFamilyAsync(token.UserId, token.FamilyId, time.GetUtcNow().UtcDateTime, ct);
                throw new DomainException(AuthErrors.RefreshTokenInvalid);
            }
        }

        var now = time.GetUtcNow().UtcDateTime;
        var (newRaw, replacement) = CreateRefreshToken(account.UserId, token.FamilyId, now, clientIp);
        if (!await refreshTokens.TryRotateAsync(token.Id, replacement, now, ct))
        {
            await refreshTokens.RevokeFamilyAsync(token.UserId, token.FamilyId, time.GetUtcNow().UtcDateTime, ct);
            throw new DomainException(AuthErrors.RefreshTokenInvalid);
        }

        return CreateSession(account, providerId, newRaw, replacement.ExpiresAtUtc);
    }

    public async Task LogoutAsync(string? refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(refreshToken))
        {
            return;
        }

        var token = await refreshTokens.FindByHashAsync(RefreshTokenCrypto.Hash(refreshToken), ct);
        if (token is not null && token.RevokedAtUtc is null)
        {
            await refreshTokens.RevokeAsync(token.Id, time.GetUtcNow().UtcDateTime, ct);
        }
    }

    private (string RawToken, RefreshToken Entity) CreateRefreshToken(
        Guid userId,
        Guid familyId,
        DateTime nowUtc,
        string? clientIp)
    {
        var rawToken = RefreshTokenCrypto.GenerateToken();
        var entity = new RefreshToken
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = RefreshTokenCrypto.Hash(rawToken),
            FamilyId = familyId,
            CreatedAtUtc = nowUtc,
            ExpiresAtUtc = nowUtc.AddDays(options.Jwt.RefreshTokenDays),
            CreatedByIp = clientIp
        };
        return (rawToken, entity);
    }

    private AuthSession CreateSession(
        StaffAccount account,
        Guid? providerId,
        string rawRefreshToken,
        DateTime refreshExpiresAtUtc)
    {
        var accessToken = jwt.Generate(account, providerId);
        var user = new AuthUserResponse(account.UserId, account.FullName, account.Role!, providerId);
        return new AuthSession(
            new AuthResponse(accessToken.Token, accessToken.ExpiresAtUtc, user),
            rawRefreshToken,
            refreshExpiresAtUtc);
    }
}
