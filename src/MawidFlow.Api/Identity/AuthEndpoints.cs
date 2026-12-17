using MawidFlow.Api.Security;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Common;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Identity;

/// <summary>
/// Minimal API endpoints for staff authentication (<c>/api/auth/*</c>).
/// </summary>
public static class AuthEndpoints
{
    private const string RefreshCookieName = "mwf_rt";
    private const string RefreshCookiePath = "/api/auth";
    private const string RequestedWithHeader = "X-Requested-With";
    private const string RequestedWithValue = "mawidflow";

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/auth")
            .WithTags("Auth");

        group.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.Auth)
            .WithRequestValidation<LoginRequest>()
            .WithName("Login")
            .WithSummary("Sign in with email and password")
            .Produces<AuthResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/refresh", RefreshAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.Auth)
            .WithName("RefreshToken")
            .WithSummary("Rotate refresh token and issue a new access token")
            .Produces<AuthResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/logout", LogoutAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.Auth)
            .WithName("Logout")
            .WithSummary("Revoke refresh token and clear session cookie")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/me", GetMe)
            .RequireAuthorization(AuthorizationPolicies.StaffAny)
            .WithName("GetCurrentUser")
            .WithSummary("Get the currently authenticated staff user")
            .Produces<AuthUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        return app;
    }

    private static async Task<Ok<AuthResponse>> LoginAsync(
        LoginRequest request,
        HttpContext httpContext,
        IAuthService authService,
        MawidFlowOptions options,
        CancellationToken ct)
    {
        var session = await authService.LoginAsync(request, GetClientIp(httpContext), ct);
        AppendRefreshCookie(httpContext, session.RefreshToken, options);
        return TypedResults.Ok(session.Response);
    }

    private static async Task<Ok<AuthResponse>> RefreshAsync(
        HttpContext httpContext,
        IAuthService authService,
        MawidFlowOptions options,
        CancellationToken ct)
    {
        if (!httpContext.Request.Headers.TryGetValue(RequestedWithHeader, out var headerValues) ||
            !string.Equals(headerValues.ToString(), RequestedWithValue, StringComparison.Ordinal))
        {
            throw new DomainException(AuthErrors.RefreshTokenInvalid);
        }

        var rawCookie = httpContext.Request.Cookies[RefreshCookieName];
        var session = await authService.RefreshAsync(rawCookie, GetClientIp(httpContext), ct);
        AppendRefreshCookie(httpContext, session.RefreshToken, options);
        return TypedResults.Ok(session.Response);
    }

    private static async Task<NoContent> LogoutAsync(
        HttpContext httpContext,
        IAuthService authService,
        CancellationToken ct)
    {
        var rawCookie = httpContext.Request.Cookies[RefreshCookieName];
        await authService.LogoutAsync(rawCookie, ct);

        httpContext.Response.Cookies.Delete(
            RefreshCookieName,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = RefreshCookiePath,
                IsEssential = true
            });

        return TypedResults.NoContent();
    }

    private static Ok<AuthUserResponse> GetMe(
        ICurrentUser currentUser,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        return TypedResults.Ok(new AuthUserResponse(
            currentUser.UserId!.Value,
            currentUser.FullName ?? string.Empty,
            currentUser.Role!,
            currentUser.ProviderId));
    }

    internal static void AppendRefreshCookie(
        HttpContext httpContext,
        string rawToken,
        MawidFlowOptions options) =>
        httpContext.Response.Cookies.Append(
            RefreshCookieName,
            rawToken,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Strict,
                Path = RefreshCookiePath,
                MaxAge = TimeSpan.FromDays(options.Jwt.RefreshTokenDays),
                IsEssential = true
            });

    internal static string? GetClientIp(HttpContext httpContext)
    {
        var ip = httpContext.Connection.RemoteIpAddress;
        if (ip is null)
        {
            return null;
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        return ip.ToString();
    }
}
