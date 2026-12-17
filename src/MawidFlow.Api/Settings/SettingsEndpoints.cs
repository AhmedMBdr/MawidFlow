using MawidFlow.Api.Security;
using MawidFlow.Application.Settings;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Settings;

/// <summary>
/// Minimal API endpoints for public and admin business settings (<c>/api/public/settings</c>, <c>/api/admin/settings</c>).
/// </summary>
public static class SettingsEndpoints
{
    public static WebApplication MapSettingsEndpoints(this WebApplication app)
    {
        app.MapGet("/api/public/settings", GetPublicAsync)
            .AllowAnonymous()
            .WithTags("Settings")
            .WithName("GetPublicSettings")
            .WithSummary("Get public white-label business settings")
            .Produces<PublicSettingsResponse>(StatusCodes.Status200OK);

        var adminGroup = app.MapGroup("/api/admin/settings")
            .WithTags("Settings");

        adminGroup.MapGet(string.Empty, GetAdminAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithName("GetAdminSettings")
            .WithSummary("Get business settings for administration")
            .Produces<AdminSettingsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        adminGroup.MapPut(string.Empty, UpdateAdminAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<UpdateBusinessSettingsRequest>()
            .WithName("UpdateAdminSettings")
            .WithSummary("Update business settings")
            .Produces<AdminSettingsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<Ok<PublicSettingsResponse>> GetPublicAsync(
        IBusinessSettingsService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetPublicAsync(ct));

    private static async Task<Ok<AdminSettingsResponse>> GetAdminAsync(
        IBusinessSettingsService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetAdminAsync(ct));

    private static async Task<Ok<AdminSettingsResponse>> UpdateAdminAsync(
        UpdateBusinessSettingsRequest request,
        IBusinessSettingsService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.UpdateAsync(request, ct));
}
