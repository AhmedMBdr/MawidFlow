using System.Net;
using System.Text;
using System.Text.Json;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Common;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class HttpPlumbingTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    private MawidFlowWebApplicationFactory CreateProductionFactory() =>
        new(
            fixture.ConnectionString,
            environmentName: "Production",
            configureExtraEndpoints: app =>
            {
                app.Map("/__test/domain-error", branch =>
                    branch.Run(_ => throw new DomainException(AuthErrors.RefreshTokenInvalid)));

                app.Map("/__test/echo", branch =>
                    branch.Run(async ctx =>
                    {
                        using var reader = new StreamReader(ctx.Request.Body);
                        var content = await reader.ReadToEndAsync();
                        ctx.Response.StatusCode = StatusCodes.Status200OK;
                        await ctx.Response.WriteAsync(content.Length.ToString());
                    }));
            });

    [Fact]
    public async Task DomainException_MapsToProblemDetails_WithCuratedDetail()
    {
        await using var factory = CreateProductionFactory();
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/__test/domain-error");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal("urn:mawidflow:problem:refresh-token-invalid", root.GetProperty("type").GetString());
        Assert.Equal(AuthErrors.RefreshTokenInvalid.Detail, root.GetProperty("detail").GetString());
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task BodyOver64KB_Returns413ProblemDetails()
    {
        await using var factory = CreateProductionFactory();
        using var client = factory.CreateClient();

        var payload = new string('a', 65_537);
        using var content = new StringContent(payload, Encoding.UTF8, "text/plain");
        var response = await client.PostAsync("/__test/echo", content);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(body);
        Assert.Equal("payload-too-large", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task BodyExactly64KB_IsAccepted()
    {
        await using var factory = CreateProductionFactory();
        using var client = factory.CreateClient();

        var payload = new string('a', 65_536);
        using var content = new StringContent(payload, Encoding.UTF8, "text/plain");
        var response = await client.PostAsync("/__test/echo", content);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("65536", await response.Content.ReadAsStringAsync());
    }
}
