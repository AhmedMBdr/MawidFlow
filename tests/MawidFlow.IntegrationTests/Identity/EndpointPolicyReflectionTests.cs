using MawidFlow.Api.Security;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class EndpointPolicyReflectionTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    [Fact]
    public async Task AppEndpoints_HaveZeroAdminPolicyViolations()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        var violations = AdminEndpointPolicyGuard.FindViolations(dataSource.Endpoints);
        Assert.Empty(violations);

        var meEndpoint = dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SingleOrDefault(e => string.Equals(e.RoutePattern.RawText, "/api/auth/me", StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(meEndpoint);
        var authData = meEndpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
        Assert.Contains(authData, a => a.Policy == AuthorizationPolicies.StaffAny);
    }

    [Fact]
    public void FindViolations_FlagsMissingUnknownAndAnonymousPolicies()
    {
        var endpoints = new Endpoint[]
        {
            CreateRouteEndpoint("/api/admin/a"),
            CreateRouteEndpoint("/api/admin/b", new AuthorizeAttribute()),
            CreateRouteEndpoint("/api/admin/c", new AuthorizeAttribute("Other")),
            CreateRouteEndpoint(
                "/api/admin/d",
                new AuthorizeAttribute(AuthorizationPolicies.StaffDesk),
                new AllowAnonymousAttribute()),
            CreateRouteEndpoint("/api/admin/e", new AuthorizeAttribute(AuthorizationPolicies.AdminOnly)),
            CreateRouteEndpoint("/API/ADMIN/f"),
            CreateRouteEndpoint("/api/public/x")
        };

        var violations = AdminEndpointPolicyGuard.FindViolations(endpoints);

        Assert.Equal(5, violations.Count);
        Assert.Contains("/api/admin/a", violations);
        Assert.Contains("/api/admin/b", violations);
        Assert.Contains("/api/admin/c", violations);
        Assert.Contains("/api/admin/d", violations);
        Assert.Contains("/API/ADMIN/f", violations);
        Assert.DoesNotContain("/api/admin/e", violations);
        Assert.DoesNotContain("/api/public/x", violations);
    }

    private static RouteEndpoint CreateRouteEndpoint(string pattern, params object[] metadata) =>
        new(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse(pattern),
            0,
            new EndpointMetadataCollection(metadata),
            pattern);
}
