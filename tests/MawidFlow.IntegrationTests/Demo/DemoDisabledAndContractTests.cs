using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Api.Security;
using MawidFlow.Application.Demo;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Demo;

[Trait("Category", "Demo")]
public sealed class DemoDisabledAndContractTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    private static readonly (string Method, string RoutePattern, string? RateLimitPolicy, Type? BodyType)[] ExpectedContracts =
    [
        ("GET", "/api/demo/status", null, null),
        ("POST", "/api/demo/login", null, typeof(DemoLoginRequest)),
        ("POST", "/api/demo/reset", RateLimiterConfig.DemoReset, typeof(DemoResetRequest)),
        ("POST", "/api/internal/demo/reset", RateLimiterConfig.InternalCron, null)
    ];

    [Fact]
    public async Task DemoDisabled_AllFourDemoEndpoints_Return404NotFound_EvenWithInvalidPayload()
    {
        await using var factory = new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "false",
                ["Bootstrap:AdminEmail"] = "admin@test.local",
                ["Bootstrap:AdminPassword"] = "TestAdmin#12345"
            });
        using var client = DemoTestData.CreateClient(factory);

        var statusResp = await client.GetAsync("/api/demo/status");
        await DemoTestData.AssertProblemAsync(statusResp, HttpStatusCode.NotFound, "not-found");

        var loginResp = await client.PostAsJsonAsync(
            "/api/demo/login",
            new { persona = "Invalid" },
            DemoTestData.JsonOptions);
        await DemoTestData.AssertProblemAsync(loginResp, HttpStatusCode.NotFound, "not-found");

        var resetResp = await client.PostAsJsonAsync(
            "/api/demo/reset",
            new { profile = "Invalid" },
            DemoTestData.JsonOptions);
        await DemoTestData.AssertProblemAsync(resetResp, HttpStatusCode.NotFound, "not-found");

        var internalResetResp = await client.PostAsync("/api/internal/demo/reset", content: null);
        await DemoTestData.AssertProblemAsync(internalResetResp, HttpStatusCode.NotFound, "not-found");
    }

    [Theory]
    [InlineData("Development", "false", HttpStatusCode.OK)]
    [InlineData("Production", "true", HttpStatusCode.OK)]
    [InlineData("Production", "false", HttpStatusCode.NotFound)]
    public async Task OpenApiDocument_ExposureMatrix_MatchesNfr031(
        string environmentName,
        string demoEnabled,
        HttpStatusCode expectedStatus)
    {
        await using var factory = new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            environmentName: environmentName,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = demoEnabled,
                ["Bootstrap:AdminEmail"] = "admin@test.local",
                ["Bootstrap:AdminPassword"] = "TestAdmin#12345"
            });
        using var client = DemoTestData.CreateClient(factory);

        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(expectedStatus, response.StatusCode);
    }

    [Fact]
    public async Task OpenApiDocument_ValidOpenApi3x_ContainsDemoRoutes_ZeroMultipart_ZeroIntegerIds()
    {
        await using var factory = new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            environmentName: "Production",
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "true"
            });
        using var client = DemoTestData.CreateClient(factory);

        var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("openapi", out var openapiVersion));
        Assert.StartsWith("3.", openapiVersion.GetString(), StringComparison.Ordinal);

        Assert.True(root.TryGetProperty("paths", out var paths));
        Assert.True(paths.TryGetProperty("/api/demo/status", out var statusPath) && statusPath.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/demo/login", out var loginPath) && loginPath.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/demo/reset", out var resetPath) && resetPath.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/internal/demo/reset", out var internalResetPath) && internalResetPath.TryGetProperty("post", out _));

        foreach (var pathEntry in paths.EnumerateObject())
        {
            if (pathEntry.Value.TryGetProperty("parameters", out var pathParams))
            {
                AssertNoIntegerIdParameters(pathEntry.Name, pathParams);
            }

            foreach (var opEntry in pathEntry.Value.EnumerateObject())
            {
                if (opEntry.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                if (opEntry.Value.TryGetProperty("requestBody", out var reqBody) &&
                    reqBody.TryGetProperty("content", out var content))
                {
                    Assert.False(
                        content.TryGetProperty("multipart/form-data", out _),
                        $"Multipart upload is forbidden (FR-041): {opEntry.Name} {pathEntry.Name}");
                }

                if (opEntry.Value.TryGetProperty("parameters", out var opParams))
                {
                    AssertNoIntegerIdParameters($"{opEntry.Name} {pathEntry.Name}", opParams);
                }
            }
        }

        if (root.TryGetProperty("components", out var components) &&
            components.TryGetProperty("schemas", out var schemas))
        {
            foreach (var schemaEntry in schemas.EnumerateObject())
            {
                AssertNoIntegerIdProperties(schemaEntry.Name, schemaEntry.Value);
            }
        }
    }

    [Fact]
    public async Task DemoEndpoints_RateLimitingAndValidationMetadata_MatchContract()
    {
        await using var factory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        Assert.Empty(AdminEndpointPolicyGuard.FindViolations(dataSource.Endpoints));

        foreach (var (method, routePattern, expectedRateLimit, expectedBodyType) in ExpectedContracts)
        {
            var endpoint = FindRouteEndpoint(dataSource, method, routePattern);
            Assert.True(endpoint is not null, $"Missing endpoint {method} {routePattern}.");

            Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());
            Assert.Empty(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>());

            var rateLimit = endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>();
            if (expectedRateLimit is null)
            {
                Assert.Null(rateLimit);
            }
            else
            {
                Assert.NotNull(rateLimit);
                Assert.Equal(expectedRateLimit, rateLimit.PolicyName);
            }

            if (expectedBodyType is not null)
            {
                var validationMeta = endpoint.Metadata.GetMetadata<RequestValidationMetadata>();
                Assert.NotNull(validationMeta);
                Assert.Equal(expectedBodyType, validationMeta.RequestType);
            }
        }
    }

    [Fact]
    public void DemoSeederSource_ContainsZeroConstraintBypassKeywords()
    {
        var repoRoot = FindRepoRoot();
        var srcDir = Path.Combine(repoRoot, "src");
        Assert.True(Directory.Exists(srcDir), $"Expected src directory at {srcDir}");

        foreach (var file in Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            var content = File.ReadAllText(file);
            Assert.DoesNotContain("session_replication_role", content, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("DEFERRABLE", content, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static void AssertNoIntegerIdParameters(string context, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var param in parameters.EnumerateArray())
        {
            if (!param.TryGetProperty("name", out var nameProp))
            {
                continue;
            }

            var name = nameProp.GetString();
            if (!IsIdName(name))
            {
                continue;
            }

            if (param.TryGetProperty("schema", out var schema) &&
                schema.TryGetProperty("type", out var typeProp))
            {
                AssertTypeNotInteger(context, paramName: name!, typeProp);
            }
        }
    }

    private static void AssertNoIntegerIdProperties(string schemaName, JsonElement schema)
    {
        if (schema.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in props.EnumerateObject())
            {
                if (!IsIdName(prop.Name))
                {
                    continue;
                }

                if (prop.Value.TryGetProperty("type", out var typeProp))
                {
                    AssertTypeNotInteger(schemaName, prop.Name, typeProp);
                }
            }
        }

        foreach (var compositeKey in new[] { "allOf", "oneOf", "anyOf" })
        {
            if (schema.TryGetProperty(compositeKey, out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    AssertNoIntegerIdProperties(schemaName, item);
                }
            }
        }
    }

    private static void AssertTypeNotInteger(string context, string paramName, JsonElement typeProp)
    {
        if (typeProp.ValueKind == JsonValueKind.String)
        {
            Assert.False(
                string.Equals(typeProp.GetString(), "integer", StringComparison.OrdinalIgnoreCase),
                $"Integer ID '{paramName}' found in '{context}' (NFR-015).");
        }
        else if (typeProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in typeProp.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    Assert.False(
                        string.Equals(item.GetString(), "integer", StringComparison.OrdinalIgnoreCase),
                        $"Integer ID '{paramName}' found in '{context}' (NFR-015).");
                }
            }
        }
    }

    private static bool IsIdName(string? name) =>
        !string.IsNullOrEmpty(name) &&
        (string.Equals(name, "id", StringComparison.OrdinalIgnoreCase) ||
         name.EndsWith("Id", StringComparison.OrdinalIgnoreCase));

    private static RouteEndpoint? FindRouteEndpoint(
        EndpointDataSource dataSource,
        string method,
        string routePattern)
    {
        var normalizedTarget = routePattern.TrimEnd('/');
        return dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SingleOrDefault(e =>
                string.Equals(e.RoutePattern.RawText?.TrimEnd('/'), normalizedTarget, StringComparison.OrdinalIgnoreCase)
                && (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                    .Contains(method, StringComparer.OrdinalIgnoreCase) ?? false));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "MawidFlow.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate MawidFlow.sln from AppContext.BaseDirectory.");
    }
}
