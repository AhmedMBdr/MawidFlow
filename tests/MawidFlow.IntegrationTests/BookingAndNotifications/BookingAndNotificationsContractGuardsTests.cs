using System.Net;
using System.Text.Json;
using MawidFlow.Api.Security;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Notifications;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.BookingAndNotifications;

[Trait("Category", "BookingAndNotifications")]
public sealed class BookingAndNotificationsContractGuardsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    public sealed record EndpointContract(
        string Method,
        string RoutePattern,
        string? ExpectedPolicy,
        string? ExpectedRateLimitPolicy,
        Type? ExpectedBodyType);

    private static readonly IReadOnlyList<EndpointContract> Phase4Contracts =
    [
        // Public Booking (3)
        new("POST", "/api/public/bookings", null, RateLimiterConfig.PublicBooking, typeof(CreatePublicBookingRequest)),
        new("POST", "/api/public/bookings/lookup", null, RateLimiterConfig.ManageLookup, typeof(LookupPublicBookingRequest)),
        new("POST", "/api/public/bookings/{referenceCode}/cancel", null, RateLimiterConfig.ManageLookup, typeof(CancelPublicBookingRequest)),

        // Admin Notifications & WhatsApp Outbox (4)
        new("POST", "/api/admin/appointments/{id:guid}/whatsapp-links", AuthorizationPolicies.StaffDesk, null, typeof(CreateWhatsAppLinkRequest)),
        new("GET", "/api/admin/notifications", AuthorizationPolicies.StaffDesk, null, null),
        new("POST", "/api/admin/notifications/{id:guid}/retry", AuthorizationPolicies.StaffDesk, null, null),
        new("POST", "/api/admin/notifications/{id:guid}/opened", AuthorizationPolicies.StaffDesk, null, null),

        // Internal Cron Sweep (1)
        new("POST", "/api/internal/notifications/sweep", null, RateLimiterConfig.InternalCron, null)
    ];

    private static readonly IReadOnlyDictionary<string, string[]> ExpectedOpenApiOperations =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["/api/public/bookings"] = ["post"],
            ["/api/public/bookings/lookup"] = ["post"],
            ["/api/public/bookings/{referenceCode}/cancel"] = ["post"],
            ["/api/admin/appointments/{id}/whatsapp-links"] = ["post"],
            ["/api/admin/notifications"] = ["get"],
            ["/api/admin/notifications/{id}/retry"] = ["post"],
            ["/api/admin/notifications/{id}/opened"] = ["post"],
            ["/api/internal/notifications/sweep"] = ["post"]
        };

    [Fact]
    public async Task Phase4Endpoints_All8ContractsMatchExpectedPoliciesRateLimitsAndValidators()
    {
        Assert.Equal(8, Phase4Contracts.Count);

        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        Assert.Empty(AdminEndpointPolicyGuard.FindViolations(dataSource.Endpoints));

        foreach (var contract in Phase4Contracts)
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

            var rateLimit = endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>();
            if (contract.ExpectedRateLimitPolicy is null)
            {
                Assert.Null(rateLimit);
            }
            else
            {
                Assert.NotNull(rateLimit);
                Assert.Equal(contract.ExpectedRateLimitPolicy, rateLimit.PolicyName);
            }

            if (contract.ExpectedBodyType is not null)
            {
                var validationMeta = endpoint.Metadata.GetMetadata<RequestValidationMetadata>();
                Assert.NotNull(validationMeta);
                Assert.Equal(contract.ExpectedBodyType, validationMeta.RequestType);
            }
        }
    }

    [Fact]
    public async Task OpenApiDocument_ReturnsOkValidJson_ContainingAllPhase4Paths()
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
