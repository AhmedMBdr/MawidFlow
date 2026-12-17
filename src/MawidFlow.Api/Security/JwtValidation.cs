using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace MawidFlow.Api.Security;

/// <summary>
/// Builds strict HS256 <see cref="TokenValidationParameters"/> for staff JWTs (NFR-012).
/// </summary>
public static class JwtValidation
{
    public static TokenValidationParameters CreateParameters(JwtSecurityOptions jwt) => new()
    {
        ValidateIssuer = true,
        ValidIssuer = jwt.Issuer,
        ValidateAudience = true,
        ValidAudience = jwt.Audience,
        ValidateLifetime = true,
        RequireExpirationTime = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
        RequireSignedTokens = true,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = AuthClaimTypes.Name,
        RoleClaimType = AuthClaimTypes.Role,
    };
}
