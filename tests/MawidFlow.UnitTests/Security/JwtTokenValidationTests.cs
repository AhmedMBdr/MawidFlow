using System.Security.Claims;
using System.Text;
using MawidFlow.Api.Security;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace MawidFlow.UnitTests.Security;

[Trait("Category", "AuthAndSecurity")]
public sealed class JwtTokenValidationTests
{
    private const string ValidSigningKey = "mawidflow-unit-test-signing-key-0123456789abcdef";

    private static JwtSecurityOptions CreateOptions(
        string issuer = "mawidflow",
        string audience = "mawidflow-staff",
        string signingKey = ValidSigningKey) =>
        new()
        {
            Issuer = issuer,
            Audience = audience,
            SigningKey = signingKey,
        };

    private static JwtTokenGenerator CreateGenerator(
        JwtSecurityOptions? jwtOptions = null,
        TimeProvider? timeProvider = null,
        int accessTokenMinutes = 15)
    {
        var mawidOptions = new MawidFlowOptions
        {
            Jwt = new JwtOptions { AccessTokenMinutes = accessTokenMinutes },
        };
        return new JwtTokenGenerator(
            Options.Create(jwtOptions ?? CreateOptions()),
            Options.Create(mawidOptions),
            timeProvider ?? TimeProvider.System);
    }

    [Fact]
    public async Task GeneratedToken_IsAccepted_WithRequiredClaims()
    {
        var opts = CreateOptions();
        var generator = CreateGenerator(opts);
        var handler = new JsonWebTokenHandler();
        var userId = Guid.CreateVersion7();
        var providerId = Guid.CreateVersion7();

        var adminAccount = new StaffAccount(userId, "Clinic Admin", StaffRoles.Admin, IsActive: true);
        var adminToken = generator.Generate(adminAccount, providerId);

        var adminResult = await handler.ValidateTokenAsync(adminToken.Token, JwtValidation.CreateParameters(opts));
        Assert.True(adminResult.IsValid);
        var adminJwt = Assert.IsType<JsonWebToken>(adminResult.SecurityToken);
        Assert.Equal(SecurityAlgorithms.HmacSha256, adminJwt.Alg);
        Assert.Equal(userId.ToString(), adminJwt.GetClaim(AuthClaimTypes.Sub).Value);
        Assert.Equal(StaffRoles.Admin, adminJwt.GetClaim(AuthClaimTypes.Role).Value);
        Assert.Equal("Clinic Admin", adminJwt.GetClaim(AuthClaimTypes.Name).Value);
        Assert.False(string.IsNullOrWhiteSpace(adminJwt.GetClaim(AuthClaimTypes.Jti).Value));
        Assert.Equal(opts.Issuer, adminJwt.Issuer);
        Assert.Contains(opts.Audience, adminJwt.Audiences);
        Assert.False(adminJwt.TryGetClaim(AuthClaimTypes.ProviderId, out _));

        var providerAccount = new StaffAccount(userId, "Dr. Layla", StaffRoles.Provider, IsActive: true);
        var providerToken = generator.Generate(providerAccount, providerId);

        var providerResult = await handler.ValidateTokenAsync(providerToken.Token, JwtValidation.CreateParameters(opts));
        Assert.True(providerResult.IsValid);
        var providerJwt = Assert.IsType<JsonWebToken>(providerResult.SecurityToken);
        Assert.Equal(providerId.ToString(), providerJwt.GetClaim(AuthClaimTypes.ProviderId).Value);
    }

    [Fact]
    public async Task AlgNoneUnsignedToken_IsRejected()
    {
        var opts = CreateOptions();
        var exp = DateTimeOffset.UtcNow.AddMinutes(15).ToUnixTimeSeconds();
        var header = Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""");
        var payload = Base64UrlEncoder.Encode(
            $$"""{"sub":"{{Guid.NewGuid()}}","role":"Admin","name":"Attacker","jti":"abc","iss":"{{opts.Issuer}}","aud":"{{opts.Audience}}","exp":{{exp}}}""");
        var unsignedToken = $"{header}.{payload}.";

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(unsignedToken, JwtValidation.CreateParameters(opts));

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task WrongAudience_IsRejected()
    {
        var opts = CreateOptions();
        var token = CreateGenerator(CreateOptions(audience: "wrong-audience"))
            .Generate(new StaffAccount(Guid.NewGuid(), "Admin", StaffRoles.Admin, true), null);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token.Token, JwtValidation.CreateParameters(opts));

        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenInvalidAudienceException>(result.Exception);
    }

    [Fact]
    public async Task WrongIssuer_IsRejected()
    {
        var opts = CreateOptions();
        var token = CreateGenerator(CreateOptions(issuer: "wrong-issuer"))
            .Generate(new StaffAccount(Guid.NewGuid(), "Admin", StaffRoles.Admin, true), null);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token.Token, JwtValidation.CreateParameters(opts));

        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenInvalidIssuerException>(result.Exception);
    }

    [Fact]
    public async Task ExpiredBeyondSkew_IsRejected()
    {
        var opts = CreateOptions();
        var pastTime = new FakeTimeProvider(DateTimeOffset.UtcNow.AddMinutes(-20));
        var token = CreateGenerator(opts, pastTime, accessTokenMinutes: 15)
            .Generate(new StaffAccount(Guid.NewGuid(), "Admin", StaffRoles.Admin, true), null);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token.Token, JwtValidation.CreateParameters(opts));

        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenExpiredException>(result.Exception);
    }

    [Fact]
    public async Task ExpiredWithinSkew_IsAccepted()
    {
        var opts = CreateOptions();
        var now = DateTimeOffset.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = opts.Issuer,
            Audience = opts.Audience,
            IssuedAt = now.AddMinutes(-15).UtcDateTime,
            NotBefore = now.AddMinutes(-15).UtcDateTime,
            Expires = now.AddSeconds(-10).UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                [AuthClaimTypes.Sub] = Guid.NewGuid().ToString(),
                [AuthClaimTypes.Role] = StaffRoles.Admin,
                [AuthClaimTypes.Name] = "Admin",
                [AuthClaimTypes.Jti] = Guid.NewGuid().ToString("N"),
            },
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(opts.SigningKey)),
                SecurityAlgorithms.HmacSha256),
        };
        var token = new JsonWebTokenHandler().CreateToken(descriptor);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token, JwtValidation.CreateParameters(opts));

        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task Hs512SignedWithSameKey_IsRejected()
    {
        var opts = CreateOptions(signingKey: ValidSigningKey + ValidSigningKey);
        var now = DateTimeOffset.UtcNow;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = opts.Issuer,
            Audience = opts.Audience,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = now.AddMinutes(15).UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                [AuthClaimTypes.Sub] = Guid.NewGuid().ToString(),
                [AuthClaimTypes.Role] = StaffRoles.Admin,
                [AuthClaimTypes.Name] = "Admin",
                [AuthClaimTypes.Jti] = Guid.NewGuid().ToString("N"),
            },
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(opts.SigningKey)),
                SecurityAlgorithms.HmacSha512),
        };
        var token = new JsonWebTokenHandler().CreateToken(descriptor);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token, JwtValidation.CreateParameters(opts));

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task SignedWithDifferentKey_IsRejected()
    {
        var opts = CreateOptions();
        var otherGenerator = CreateGenerator(CreateOptions(signingKey: "different-signing-key-0123456789abcdef0123"));
        var token = otherGenerator
            .Generate(new StaffAccount(Guid.NewGuid(), "Admin", StaffRoles.Admin, true), null);

        var result = await new JsonWebTokenHandler()
            .ValidateTokenAsync(token.Token, JwtValidation.CreateParameters(opts));

        Assert.False(result.IsValid);
        Assert.IsType<SecurityTokenSignatureKeyNotFoundException>(result.Exception);
    }

    [Fact]
    public void SigningKeyShorterThan32Bytes_FailsOptionsValidation()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "mawidflow",
                ["Jwt:Audience"] = "mawidflow-staff",
                ["Jwt:SigningKey"] = "too-short-key",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddMawidFlowSecurity();

        using var provider = services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<JwtSecurityOptions>>();

        Assert.Throws<OptionsValidationException>(() => _ = options.Value);
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
