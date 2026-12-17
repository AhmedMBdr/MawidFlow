using System.Net;
using System.Text.Json;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class ProxyTrustTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    private MawidFlowWebApplicationFactory CreateFactory(string? sharedSecret = "test-proxy-secret") =>
        new(
            fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["Proxy:SharedSecret"] = sharedSecret
            },
            configureExtraEndpoints: app =>
                app.Map("/__test/ip", branch =>
                    branch.Run(ctx => ctx.Response.WriteAsJsonAsync(new
                    {
                        ip = ctx.Connection.RemoteIpAddress?.ToString(),
                        hasSecret = ctx.Request.Headers.ContainsKey("X-MWF-Proxy-Secret")
                    }))));

    [Fact]
    public async Task ForwardedFor_WithMatchingSecret_IsTrusted()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/ip");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");
        request.Headers.Add("X-MWF-Proxy-Secret", "test-proxy-secret");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("203.0.113.7", doc.RootElement.GetProperty("ip").GetString());
    }

    [Fact]
    public async Task ForwardedFor_WithoutSecret_IsIgnored()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/ip");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotEqual("203.0.113.7", doc.RootElement.GetProperty("ip").GetString());
    }

    [Theory]
    [InlineData("wrong-proxy-secret")]
    [InlineData("x")]
    public async Task ForwardedFor_WithWrongOrDifferentLengthSecret_IsIgnored(string wrongSecret)
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/ip");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");
        request.Headers.Add("X-MWF-Proxy-Secret", wrongSecret);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotEqual("203.0.113.7", doc.RootElement.GetProperty("ip").GetString());
    }

    [Fact]
    public async Task ForwardedFor_WhenSecretNotConfigured_IsIgnored_EvenWithEmptyHeader()
    {
        await using var factory = CreateFactory(sharedSecret: "");
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/ip");
        request.Headers.Add("X-Forwarded-For", "203.0.113.7");
        request.Headers.Add("X-MWF-Proxy-Secret", "");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotEqual("203.0.113.7", doc.RootElement.GetProperty("ip").GetString());
    }

    [Fact]
    public async Task ProxySecretHeader_IsStrippedBeforeDownstream()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/__test/ip");
        request.Headers.Add("X-MWF-Proxy-Secret", "test-proxy-secret");

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.False(doc.RootElement.GetProperty("hasSecret").GetBoolean());
    }
}
