using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace MawidFlow.IntegrationTests.Demo;

public static class DemoTestData
{
    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public static HttpClient CreateClient(MawidFlowWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });

    public static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("code", out var codeProp), $"Missing 'code' in ProblemDetails: {body}");
        Assert.Equal(expectedCode, codeProp.GetString());
        Assert.True(root.TryGetProperty("type", out var typeProp), $"Missing 'type' in ProblemDetails: {body}");
        Assert.Equal($"urn:mawidflow:problem:{expectedCode}", typeProp.GetString());
    }
}
