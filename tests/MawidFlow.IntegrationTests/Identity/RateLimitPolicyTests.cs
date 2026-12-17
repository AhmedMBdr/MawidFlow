using System.Net;
using System.Text.Json;
using MawidFlow.Api.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class RateLimitPolicyTests
{
    private static async Task<WebApplication> BuildTestAppAsync(
        IReadOnlyDictionary<string, string?>? config = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();

        if (config is not null)
        {
            builder.Configuration.AddInMemoryCollection(config);
        }

        builder.Services.AddMawidFlowRateLimiting();

        var app = builder.Build();

        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Headers.TryGetValue("X-Test-Ip", out var ip)
                && IPAddress.TryParse(ip.ToString(), out var parsed))
            {
                ctx.Connection.RemoteIpAddress = parsed;
            }

            await next(ctx);
        });

        app.UseRateLimiter();

        app.MapGet("/rl/none", () => TypedResults.Ok());
        app.MapGet($"/rl/{RateLimiterConfig.Auth}", () => TypedResults.Ok())
            .RequireRateLimiting(RateLimiterConfig.Auth);
        app.MapGet($"/rl/{RateLimiterConfig.PublicBooking}", () => TypedResults.Ok())
            .RequireRateLimiting(RateLimiterConfig.PublicBooking);
        app.MapGet($"/rl/{RateLimiterConfig.PublicSlots}", () => TypedResults.Ok())
            .RequireRateLimiting(RateLimiterConfig.PublicSlots);
        app.MapGet($"/rl/{RateLimiterConfig.ManageLookup}", () => TypedResults.Ok())
            .RequireRateLimiting(RateLimiterConfig.ManageLookup);
        app.MapGet($"/rl/{RateLimiterConfig.DemoReset}", () => TypedResults.Ok())
            .RequireRateLimiting(RateLimiterConfig.DemoReset);
        app.MapGet($"/rl/{RateLimiterConfig.InternalCron}", () => TypedResults.Ok())
            .RequireRateLimiting(RateLimiterConfig.InternalCron);

        await app.StartAsync();
        return app;
    }

    private static async Task<HttpResponseMessage> SendWithIpAsync(
        HttpClient client,
        string path,
        string ip = "198.51.100.10")
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Test-Ip", ip);
        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData("none", 300)]
    [InlineData("auth", 5)]
    [InlineData("public-booking", 10)]
    [InlineData("public-slots", 120)]
    [InlineData("manage-lookup", 5)]
    [InlineData("demo-reset", 1)]
    [InlineData("internal-cron", 10)]
    public async Task Policy_RejectsRequestAfterLimit_With429ProblemAndRetryAfter(
        string policyName,
        int limit)
    {
        await using var app = await BuildTestAppAsync(new Dictionary<string, string?>
        {
            ["MawidFlow:Demo:Enabled"] = "false"
        });
        using var client = app.GetTestClient();
        var path = $"/rl/{policyName}";

        for (var i = 0; i < limit; i++)
        {
            using var okResponse = await SendWithIpAsync(client, path);
            Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        }

        using var rejected = await SendWithIpAsync(client, path);
        var body = await rejected.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal("application/problem+json", rejected.Content.Headers.ContentType?.MediaType);
        Assert.True(rejected.Headers.TryGetValues("Retry-After", out var retryValues));
        var retryRaw = Assert.Single(retryValues);
        Assert.True(int.TryParse(retryRaw, out var retrySeconds) && retrySeconds >= 1,
            $"Expected integer Retry-After >= 1, got '{retryRaw}'.");

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal("rate-limited", root.GetProperty("code").GetString());
        Assert.Equal("urn:mawidflow:problem:rate-limited", root.GetProperty("type").GetString());
    }

    [Fact]
    public async Task PublicBooking_WhenDemoEnabled_Allows30PerMinute()
    {
        await using var app = await BuildTestAppAsync(new Dictionary<string, string?>
        {
            ["MawidFlow:Demo:Enabled"] = "true"
        });
        using var client = app.GetTestClient();

        for (var i = 0; i < 30; i++)
        {
            using var okResponse = await SendWithIpAsync(client, $"/rl/{RateLimiterConfig.PublicBooking}");
            Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        }

        using var rejected = await SendWithIpAsync(client, $"/rl/{RateLimiterConfig.PublicBooking}");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
    }

    [Fact]
    public async Task Auth_IsPartitionedPerClientIp()
    {
        await using var app = await BuildTestAppAsync();
        using var client = app.GetTestClient();
        var path = $"/rl/{RateLimiterConfig.Auth}";

        for (var i = 0; i < 5; i++)
        {
            using var okResponse = await SendWithIpAsync(client, path, "198.51.100.1");
            Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        }

        using var rejectedIpA = await SendWithIpAsync(client, path, "198.51.100.1");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejectedIpA.StatusCode);

        using var okIpB = await SendWithIpAsync(client, path, "198.51.100.2");
        Assert.Equal(HttpStatusCode.OK, okIpB.StatusCode);
    }

    [Fact]
    public async Task DemoReset_IsOneGlobalPartition()
    {
        await using var app = await BuildTestAppAsync();
        using var client = app.GetTestClient();
        var path = $"/rl/{RateLimiterConfig.DemoReset}";

        using var okIpA = await SendWithIpAsync(client, path, "198.51.100.1");
        Assert.Equal(HttpStatusCode.OK, okIpA.StatusCode);

        using var rejectedIpB = await SendWithIpAsync(client, path, "198.51.100.2");
        Assert.Equal(HttpStatusCode.TooManyRequests, rejectedIpB.StatusCode);
    }

    [Fact]
    public async Task Disabled_NeverRejects()
    {
        await using var app = await BuildTestAppAsync(new Dictionary<string, string?>
        {
            ["RateLimiting:Enabled"] = "false"
        });
        using var client = app.GetTestClient();

        for (var i = 0; i < 400; i++)
        {
            using var okNone = await SendWithIpAsync(client, "/rl/none");
            Assert.Equal(HttpStatusCode.OK, okNone.StatusCode);
        }

        for (var i = 0; i < 20; i++)
        {
            using var okAuth = await SendWithIpAsync(client, $"/rl/{RateLimiterConfig.Auth}");
            Assert.Equal(HttpStatusCode.OK, okAuth.StatusCode);
        }
    }
}
