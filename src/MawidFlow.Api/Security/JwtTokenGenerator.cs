using System.Text;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace MawidFlow.Api.Security;

/// <summary>
/// Generates HS256 JWT access tokens for verified staff accounts.
/// </summary>
public sealed class JwtTokenGenerator(
    IOptions<JwtSecurityOptions> jwtOptions,
    IOptions<MawidFlowOptions> mawidFlowOptions,
    TimeProvider timeProvider) : IJwtTokenGenerator
{
    private readonly JsonWebTokenHandler _handler = new();

    public AccessToken Generate(StaffAccount account, Guid? providerId)
    {
        var jwt = jwtOptions.Value;
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var expiresAtUtc = now.AddMinutes(mawidFlowOptions.Value.Jwt.AccessTokenMinutes);

        var claims = new Dictionary<string, object>
        {
            [AuthClaimTypes.Sub] = account.UserId.ToString(),
            [AuthClaimTypes.Role] = account.Role ?? throw new InvalidOperationException("StaffAccount must have a role."),
            [AuthClaimTypes.Name] = account.FullName,
            [AuthClaimTypes.Jti] = Guid.NewGuid().ToString("N"),
        };

        if (account.Role == StaffRoles.Provider && providerId.HasValue)
        {
            claims[AuthClaimTypes.ProviderId] = providerId.Value.ToString();
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expiresAtUtc,
            Claims = claims,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };

        var token = _handler.CreateToken(descriptor);
        return new AccessToken(token, expiresAtUtc);
    }
}
