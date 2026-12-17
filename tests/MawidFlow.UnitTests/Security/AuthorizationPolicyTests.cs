using System.Security.Claims;
using MawidFlow.Api.Security;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.UnitTests.Security;

[Trait("Category", "AuthAndSecurity")]
public sealed class AuthorizationPolicyTests
{
    private static IAuthorizationService CreateAuthorizationService()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "mawidflow",
                ["Jwt:Audience"] = "mawidflow-staff",
                ["Jwt:SigningKey"] = "mawidflow-unit-test-signing-key-0123456789abcdef",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(config);
        services.Configure<MawidFlowOptions>(config.GetSection(MawidFlowOptions.SectionName));
        services.AddMawidFlowSecurity();

        var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IAuthorizationService>();
    }

    private static ClaimsPrincipal CreatePrincipal(string role, string? providerId = null, bool authenticated = true)
    {
        var claims = new List<Claim>
        {
            new(AuthClaimTypes.Sub, Guid.NewGuid().ToString()),
            new(AuthClaimTypes.Name, "Test User"),
            new(AuthClaimTypes.Role, role),
        };

        if (providerId is not null)
        {
            claims.Add(new Claim(AuthClaimTypes.ProviderId, providerId));
        }

        var identity = authenticated
            ? new ClaimsIdentity(claims, "Bearer", AuthClaimTypes.Name, AuthClaimTypes.Role)
            : new ClaimsIdentity(claims);

        return new ClaimsPrincipal(identity);
    }

    [Fact]
    public async Task AdminOnly_AllowsOnlyAdmin()
    {
        var auth = CreateAuthorizationService();

        Assert.True((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Admin), AuthorizationPolicies.AdminOnly)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Receptionist), AuthorizationPolicies.AdminOnly)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Provider, Guid.NewGuid().ToString()), AuthorizationPolicies.AdminOnly)).Succeeded);
    }

    [Fact]
    public async Task StaffDesk_AllowsAdminAndReceptionist_DeniesProvider()
    {
        var auth = CreateAuthorizationService();

        Assert.True((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Admin), AuthorizationPolicies.StaffDesk)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Receptionist), AuthorizationPolicies.StaffDesk)).Succeeded);
        Assert.False((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Provider, Guid.NewGuid().ToString()), AuthorizationPolicies.StaffDesk)).Succeeded);
    }

    [Fact]
    public async Task StaffAny_AllowsProviderWithProviderId()
    {
        var auth = CreateAuthorizationService();
        var provider = CreatePrincipal(StaffRoles.Provider, Guid.NewGuid().ToString());

        Assert.True((await auth.AuthorizeAsync(provider, AuthorizationPolicies.StaffAny)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Admin), AuthorizationPolicies.StaffAny)).Succeeded);
        Assert.True((await auth.AuthorizeAsync(CreatePrincipal(StaffRoles.Receptionist), AuthorizationPolicies.StaffAny)).Succeeded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    public async Task StaffAny_DeniesProviderWithoutOrMalformedProviderId(string? providerId)
    {
        var auth = CreateAuthorizationService();
        var provider = CreatePrincipal(StaffRoles.Provider, providerId);

        Assert.False((await auth.AuthorizeAsync(provider, AuthorizationPolicies.StaffAny)).Succeeded);
    }

    [Fact]
    public async Task AllPolicies_DenyUnauthenticatedAndUnknownRole()
    {
        var auth = CreateAuthorizationService();
        var unauthenticated = new ClaimsPrincipal(new ClaimsIdentity());
        var unknownRole = CreatePrincipal("Customer");

        foreach (var policy in AuthorizationPolicies.All)
        {
            Assert.False((await auth.AuthorizeAsync(unauthenticated, policy)).Succeeded);
            Assert.False((await auth.AuthorizeAsync(unknownRole, policy)).Succeeded);
        }
    }
}
