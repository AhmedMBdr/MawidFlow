using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FluentValidation;
using MawidFlow.Api.Security;
using MawidFlow.Application;
using MawidFlow.Application.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class ValidationFilterTests
{
    private static async Task<WebApplication> BuildTestAppAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddValidatorsFromAssemblyContaining<ApplicationAssemblyMarker>();

        var app = builder.Build();
        app.MapPost("/v", (LoginRequest r) => TypedResults.Ok())
            .WithRequestValidation<LoginRequest>();

        await app.StartAsync();
        return app;
    }

    [Fact]
    public async Task InvalidBody_Returns400_WithCamelCaseStableKeys()
    {
        await using var app = await BuildTestAppAsync();
        using var client = app.GetTestClient();

        var response = await client.PostAsJsonAsync("/v", new LoginRequest("not-an-email", "secret123"));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;
        Assert.Equal("validation-failed", root.GetProperty("code").GetString());
        Assert.Equal("EMAIL_INVALID", root.GetProperty("errors").GetProperty("email")[0].GetString());
    }

    [Fact]
    public async Task ValidBody_ReachesHandler()
    {
        await using var app = await BuildTestAppAsync();
        using var client = app.GetTestClient();

        var response = await client.PostAsJsonAsync("/v", new LoginRequest("admin@mawidflow.local", "secret123"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
