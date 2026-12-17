using MawidFlow.Api.Security;
using MawidFlow.Application.Catalog;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Catalog;

/// <summary>
/// Minimal API endpoints for reading and replacing provider weekly split-shift working hours
/// (<c>/api/admin/providers/{id}/working-hours</c>).
/// </summary>
public static class WorkingHoursEndpoints
{
    public static WebApplication MapWorkingHoursEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/providers/{id:guid}/working-hours")
            .WithTags("WorkingHours");

        group.MapGet(string.Empty, GetAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("GetProviderWorkingHours")
            .WithSummary("Get a provider's 7-day weekly split-shift working hours")
            .Produces<WorkingHoursResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut(string.Empty, ReplaceAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<UpdateWorkingHoursRequest>()
            .WithName("ReplaceProviderWorkingHours")
            .WithSummary("Atomically replace a provider's weekly split-shift working hours")
            .Produces<WorkingHoursResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<WorkingHoursResponse>> GetAsync(
        Guid id,
        IWorkingHoursService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetAsync(id, ct));

    private static async Task<Ok<WorkingHoursResponse>> ReplaceAsync(
        Guid id,
        UpdateWorkingHoursRequest request,
        IWorkingHoursService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.ReplaceAsync(id, request, ct));
}
