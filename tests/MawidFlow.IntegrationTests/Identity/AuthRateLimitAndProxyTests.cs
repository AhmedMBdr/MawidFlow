using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Identity;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class AuthRateLimitAndProxyTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    private const string SharedSecret = "test-proxy-secret";

    private MawidFlowWebApplicationFactory CreateFactory() =>
        new(
            fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["RateLimiting:Enabled"] = "true",
                ["Proxy:SharedSecret"] = SharedSecret
            });

    private static HttpRequestMessage CreateLoginRequest(
        string email,
        string password,
        string? forwardedFor = null,
        string? proxySecret = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new LoginRequest(email, password))
        };

        if (forwardedFor is not null)
        {
            req.Headers.Add("X-Forwarded-For", forwardedFor);
        }

        if (proxySecret is not null)
        {
            req.Headers.Add("X-MWF-Proxy-Secret", proxySecret);
        }

        return req;
    }

    [Fact]
    public async Task Login_SixthAttemptWithinMinute_Returns429_WithRetryAfter()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            using var req = CreateLoginRequest("nobody@mawidflow.test", "WrongPass1!");
            var resp = await client.SendAsync(req);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, resp.StatusCode);
        }

        using var sixthReq = CreateLoginRequest("nobody@mawidflow.test", "WrongPass1!");
        var sixthResp = await client.SendAsync(sixthReq);

        Assert.Equal(HttpStatusCode.TooManyRequests, sixthResp.StatusCode);
        Assert.True(sixthResp.Headers.TryGetValues("Retry-After", out var retryAfter));
        Assert.True(int.TryParse(retryAfter.Single(), out var seconds) && seconds >= 1);

        using var doc = JsonDocument.Parse(await sixthResp.Content.ReadAsStringAsync());
        Assert.Equal("urn:mawidflow:problem:rate-limited", doc.RootElement.GetProperty("type").GetString());
    }

    [Fact]
    public async Task TrustedForwardedIps_GetSeparateAuthPartitions()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        for (var i = 0; i < 5; i++)
        {
            using var req = CreateLoginRequest(
                "nobody@mawidflow.test",
                "WrongPass1!",
                forwardedFor: "198.51.100.1",
                proxySecret: SharedSecret);
            var resp = await client.SendAsync(req);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, resp.StatusCode);
        }

        using var otherIpReq = CreateLoginRequest(
            "nobody@mawidflow.test",
            "WrongPass1!",
            forwardedFor: "198.51.100.2",
            proxySecret: SharedSecret);
        var otherIpResp = await client.SendAsync(otherIpReq);

        Assert.NotEqual(HttpStatusCode.TooManyRequests, otherIpResp.StatusCode);
    }

    [Fact]
    public async Task UntrustedForwardedFor_SharesSocketPartition()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();

        for (var i = 1; i <= 5; i++)
        {
            using var req = CreateLoginRequest(
                "nobody@mawidflow.test",
                "WrongPass1!",
                forwardedFor: $"198.51.100.{i}");
            var resp = await client.SendAsync(req);
            Assert.NotEqual(HttpStatusCode.TooManyRequests, resp.StatusCode);
        }

        using var sixthReq = CreateLoginRequest(
            "nobody@mawidflow.test",
            "WrongPass1!",
            forwardedFor: "198.51.100.99");
        var sixthResp = await client.SendAsync(sixthReq);

        Assert.Equal(HttpStatusCode.TooManyRequests, sixthResp.StatusCode);
    }

    [Fact]
    public async Task TrustedLogin_StoresForwardedIpAsCreatedByIp()
    {
        await using var factory = CreateFactory();
        var trustedUser = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        var untrustedUser = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = factory.CreateClient();

        using var trustedReq = CreateLoginRequest(
            trustedUser.Email,
            trustedUser.Password,
            forwardedFor: "203.0.113.7",
            proxySecret: SharedSecret);
        var trustedResp = await client.SendAsync(trustedReq);
        Assert.Equal(HttpStatusCode.OK, trustedResp.StatusCode);

        using var untrustedReq = CreateLoginRequest(
            untrustedUser.Email,
            untrustedUser.Password,
            forwardedFor: "203.0.113.7");
        var untrustedResp = await client.SendAsync(untrustedReq);
        Assert.Equal(HttpStatusCode.OK, untrustedResp.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var trustedToken = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(rt => rt.UserId == trustedUser.Id);
        Assert.Equal("203.0.113.7", trustedToken.CreatedByIp);

        var untrustedToken = await db.RefreshTokens
            .AsNoTracking()
            .SingleAsync(rt => rt.UserId == untrustedUser.Id);
        Assert.NotEqual("203.0.113.7", untrustedToken.CreatedByIp);
    }
}
