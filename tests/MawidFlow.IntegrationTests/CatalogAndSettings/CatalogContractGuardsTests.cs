using System.Net;
using System.Text.Json;
using MawidFlow.Api.Security;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

[Trait("Category", "CatalogAndSettings")]
public sealed class CatalogContractGuardsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    public sealed record EndpointContract(string Method, string RoutePattern, string? ExpectedPolicy);

    private static readonly IReadOnlyList<EndpointContract> Phase3Contracts =
    [
        // Settings (3)
        new("GET", "/api/public/settings", null),
        new("GET", "/api/admin/settings", AuthorizationPolicies.AdminOnly),
        new("PUT", "/api/admin/settings", AuthorizationPolicies.AdminOnly),

        // Services (4)
        new("GET", "/api/public/services", null),
        new("GET", "/api/admin/services", AuthorizationPolicies.StaffDesk),
        new("POST", "/api/admin/services", AuthorizationPolicies.AdminOnly),
        new("PUT", "/api/admin/services/{id:guid}", AuthorizationPolicies.AdminOnly),

        // Providers (5)
        new("GET", "/api/public/services/{serviceId:guid}/providers", null),
        new("GET", "/api/admin/providers", AuthorizationPolicies.StaffDesk),
        new("POST", "/api/admin/providers", AuthorizationPolicies.AdminOnly),
        new("PUT", "/api/admin/providers/{id:guid}", AuthorizationPolicies.AdminOnly),
        new("PUT", "/api/admin/providers/{id:guid}/services", AuthorizationPolicies.AdminOnly),

        // WorkingHours (2)
        new("GET", "/api/admin/providers/{id:guid}/working-hours", AuthorizationPolicies.StaffDesk),
        new("PUT", "/api/admin/providers/{id:guid}/working-hours", AuthorizationPolicies.AdminOnly),

        // BlockedSlots (3)
        new("GET", "/api/admin/blocked-slots", AuthorizationPolicies.StaffDesk),
        new("POST", "/api/admin/blocked-slots", AuthorizationPolicies.AdminOnly),
        new("DELETE", "/api/admin/blocked-slots/{id:guid}", AuthorizationPolicies.AdminOnly),

        // PublicSlots (1)
        new("GET", "/api/public/slots", null),

        // Users (4)
        new("GET", "/api/admin/users", AuthorizationPolicies.AdminOnly),
        new("POST", "/api/admin/users", AuthorizationPolicies.AdminOnly),
        new("PUT", "/api/admin/users/{id:guid}", AuthorizationPolicies.AdminOnly),
        new("POST", "/api/admin/users/{id:guid}/reset-password", AuthorizationPolicies.AdminOnly)
    ];

    private static readonly IReadOnlyDictionary<string, string[]> ExpectedOpenApiOperations =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["/api/public/settings"] = ["get"],
            ["/api/admin/settings"] = ["get", "put"],
            ["/api/public/services"] = ["get"],
            ["/api/admin/services"] = ["get", "post"],
            ["/api/admin/services/{id}"] = ["put"],
            ["/api/public/services/{serviceId}/providers"] = ["get"],
            ["/api/admin/providers"] = ["get", "post"],
            ["/api/admin/providers/{id}"] = ["put"],
            ["/api/admin/providers/{id}/services"] = ["put"],
            ["/api/admin/providers/{id}/working-hours"] = ["get", "put"],
            ["/api/admin/blocked-slots"] = ["get", "post"],
            ["/api/admin/blocked-slots/{id}"] = ["delete"],
            ["/api/public/slots"] = ["get"],
            ["/api/admin/users"] = ["get", "post"],
            ["/api/admin/users/{id}"] = ["put"],
            ["/api/admin/users/{id}/reset-password"] = ["post"]
        };

    [Fact]
    public async Task CatalogAndUsers_ExposeZeroDeleteEndpoints()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        var forbiddenDeletePrefixes = new[]
        {
            "/api/admin/services",
            "/api/admin/providers",
            "/api/admin/users"
        };

        var forbiddenDeleteEndpoints = dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .Where(e =>
            {
                var methods = e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods;
                var raw = NormalizeRoute(e.RoutePattern.RawText);
                return methods is not null
                    && methods.Contains("DELETE", StringComparer.OrdinalIgnoreCase)
                    && forbiddenDeletePrefixes.Any(prefix =>
                        raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            })
            .Select(e => e.RoutePattern.RawText)
            .ToArray();

        Assert.Empty(forbiddenDeleteEndpoints);

        var blockedSlotDelete = FindRouteEndpoint(dataSource, "DELETE", "/api/admin/blocked-slots/{id:guid}");
        Assert.NotNull(blockedSlotDelete);
    }

    [Fact]
    public async Task Phase3Endpoints_All22ContractsMatchExpectedPoliciesAndRateLimiting()
    {
        Assert.Equal(22, Phase3Contracts.Count);

        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        Assert.Empty(AdminEndpointPolicyGuard.FindViolations(dataSource.Endpoints));

        foreach (var contract in Phase3Contracts)
        {
            var endpoint = FindRouteEndpoint(dataSource, contract.Method, contract.RoutePattern);
            Assert.True(
                endpoint is not null,
                $"Expected endpoint {contract.Method} {contract.RoutePattern} was not registered.");

            if (contract.ExpectedPolicy is null)
            {
                Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
                Assert.Empty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());
            }
            else
            {
                Assert.Null(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
                var authData = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>();
                Assert.Contains(authData, a => a.Policy == contract.ExpectedPolicy);
            }
        }

        var publicSlotsEndpoint = FindRouteEndpoint(dataSource, "GET", "/api/public/slots");
        Assert.NotNull(publicSlotsEndpoint);
        var rateLimit = publicSlotsEndpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        Assert.NotNull(rateLimit);
        Assert.Equal(RateLimiterConfig.PublicSlots, rateLimit.PolicyName);
    }

    [Fact]
    public async Task OpenApiDocument_ReturnsOkValidJson_ContainingAllPhase3Paths()
    {
        await using var factory = new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            environmentName: "Development");
        using var client = CatalogTestData.CreateClient(factory);

        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);

        Assert.True(doc.RootElement.TryGetProperty("openapi", out _));
        Assert.True(doc.RootElement.TryGetProperty("paths", out var paths));
        Assert.Equal(JsonValueKind.Object, paths.ValueKind);

        foreach (var (path, expectedMethods) in ExpectedOpenApiOperations)
        {
            Assert.True(
                paths.TryGetProperty(path, out var pathItem),
                $"OpenAPI document is missing path '{path}'.");

            foreach (var method in expectedMethods)
            {
                Assert.True(
                    pathItem.TryGetProperty(method, out _),
                    $"OpenAPI path '{path}' is missing operation '{method}'.");
            }
        }

        var softDeleteOnlyPaths = new[]
        {
            "/api/admin/services",
            "/api/admin/services/{id}",
            "/api/admin/providers",
            "/api/admin/providers/{id}",
            "/api/admin/users",
            "/api/admin/users/{id}"
        };

        foreach (var path in softDeleteOnlyPaths)
        {
            if (paths.TryGetProperty(path, out var pathItem))
            {
                Assert.False(
                    pathItem.TryGetProperty("delete", out _),
                    $"OpenAPI path '{path}' must not expose a DELETE operation.");
            }
        }
    }

    private static RouteEndpoint? FindRouteEndpoint(
        EndpointDataSource dataSource,
        string method,
        string routePattern)
    {
        var normalizedTarget = NormalizeRoute(routePattern);

        return dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SingleOrDefault(e =>
                string.Equals(NormalizeRoute(e.RoutePattern.RawText), normalizedTarget, StringComparison.OrdinalIgnoreCase)
                && (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                    .Contains(method, StringComparer.OrdinalIgnoreCase) ?? false));
    }

    private static string NormalizeRoute(string? rawText)
    {
        if (string.IsNullOrEmpty(rawText))
        {
            return "/";
        }

        var trimmed = rawText.TrimEnd('/');
        return trimmed.Length == 0 ? "/" : trimmed;
    }
}
