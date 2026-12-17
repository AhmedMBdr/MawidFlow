using MawidFlow.Api.Identity;
using MawidFlow.Api.Security;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Demo;
using MawidFlow.Application.Identity;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Demo;

/// <summary>
/// Minimal API endpoints for demo status, one-click persona login, and dataset resets.
/// </summary>
public static class DemoEndpoints
{
    public static WebApplication MapDemoEndpoints(this WebApplication app)
    {
        var demoGroup = app.MapGroup("/api/demo")
            .WithTags("Demo")
            .WithMetadata(new DemoEndpointMetadata());

        demoGroup.MapGet("/status", GetStatusAsync)
            .AllowAnonymous()
            .AddEndpointFilter<DemoEnabledEndpointFilter>()
            .WithName("GetDemoStatus")
            .WithSummary("Get current demo mode status, active profile, and last reset timestamp")
            .Produces<DemoStatusResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status404NotFound);

        demoGroup.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .AddEndpointFilter<DemoEnabledEndpointFilter>()
            .WithRequestValidation<DemoLoginRequest>()
            .WithName("DemoLogin")
            .WithSummary("Sign in as a predefined demo persona")
            .Produces<AuthResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        demoGroup.MapPost("/reset", ResetAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.DemoReset)
            .AddEndpointFilter<DemoEnabledEndpointFilter>()
            .WithRequestValidation<DemoResetRequest>()
            .WithName("ResetDemo")
            .WithSummary("Reset the shared demo dataset to the requested regional profile")
            .Produces<DemoResetResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        app.MapPost("/api/internal/demo/reset", InternalResetAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.InternalCron)
            .WithMetadata(new DemoEndpointMetadata())
            .AddEndpointFilter<DemoEnabledEndpointFilter>()
            .WithTags("Demo")
            .WithName("InternalResetDemo")
            .WithSummary("Reset the shared demo dataset for the current profile via internal cron")
            .Produces<DemoResetResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    private static async Task<Ok<DemoStatusResponse>> GetStatusAsync(
        IDemoService demoService,
        CancellationToken ct) =>
        TypedResults.Ok(await demoService.GetStatusAsync(ct));

    private static async Task<Ok<AuthResponse>> LoginAsync(
        DemoLoginRequest request,
        HttpContext httpContext,
        IDemoService demoService,
        MawidFlowOptions options,
        CancellationToken ct)
    {
        var session = await demoService.LoginPersonaAsync(request, AuthEndpoints.GetClientIp(httpContext), ct);
        AuthEndpoints.AppendRefreshCookie(httpContext, session.RefreshToken, options);
        return TypedResults.Ok(session.Response);
    }

    private static async Task<Ok<DemoResetResponse>> ResetAsync(
        DemoResetRequest request,
        IDemoService demoService,
        CancellationToken ct) =>
        TypedResults.Ok(await demoService.ResetAsync(request, ct));

    private static async Task<Ok<DemoResetResponse>> InternalResetAsync(
        HttpContext httpContext,
        IConfiguration configuration,
        IDemoService demoService,
        CancellationToken ct)
    {
        CronKeyValidator.EnsureValid(httpContext, configuration["Cron:Key"]);
        return TypedResults.Ok(await demoService.ResetCurrentProfileInternalAsync(ct));
    }
}
