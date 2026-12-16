using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MawidFlow.Api.Endpoints;

public static class HealthEndpoints
{
    public static WebApplication MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health", GetHealthAsync)
            .WithName("GetHealth")
            .WithSummary("Health check")
            .WithDescription("Returns API and database readiness status.")
            .Produces<HealthResponse>(StatusCodes.Status200OK)
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous();

        return app;
    }

    private static async Task<Results<Ok<HealthResponse>, JsonHttpResult<HealthResponse>>> GetHealthAsync(
        HealthCheckService healthCheckService,
        CancellationToken cancellationToken)
    {
        var report = await healthCheckService.CheckHealthAsync(cancellationToken);
        var checks = report.Entries.ToDictionary(
            entry => entry.Key,
            entry => entry.Value.Status.ToString());

        var payload = new HealthResponse(report.Status.ToString(), checks);

        return report.Status == HealthStatus.Healthy
            ? TypedResults.Ok(payload)
            : TypedResults.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
    }
}

/// <summary>Health check status payload.</summary>
public sealed record HealthResponse(
    string Status,
    IReadOnlyDictionary<string, string> Checks);
