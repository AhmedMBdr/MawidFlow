using MawidFlow.Api.Security;
using MawidFlow.Application.Catalog;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Catalog;

/// <summary>
/// Minimal API endpoints for listing, creating, and deleting blocked time slots
/// (<c>/api/admin/blocked-slots</c>).
/// </summary>
public static class BlockedSlotEndpoints
{
    public static WebApplication MapBlockedSlotEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/admin/blocked-slots")
            .WithTags("BlockedSlots");

        group.MapGet(string.Empty, ListAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("ListBlockedSlots")
            .WithSummary("List provider-specific or clinic-wide blocked time slots intersecting a UTC range")
            .Produces<IReadOnlyList<BlockedSlotResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost(string.Empty, CreateAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithRequestValidation<CreateBlockedSlotRequest>()
            .WithName("CreateBlockedSlot")
            .WithSummary("Create a provider-specific or clinic-wide blocked time slot")
            .Produces<BlockedSlotResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeleteAsync)
            .RequireAuthorization(AuthorizationPolicies.AdminOnly)
            .WithName("DeleteBlockedSlot")
            .WithSummary("Delete an existing blocked time slot")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Ok<IReadOnlyList<BlockedSlotResponse>>> ListAsync(
        DateTime fromUtc,
        DateTime toUtc,
        Guid? providerId,
        IBlockedSlotService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.ListAsync(fromUtc, toUtc, providerId, ct));

    private static async Task<Created<BlockedSlotResponse>> CreateAsync(
        CreateBlockedSlotRequest request,
        IBlockedSlotService service,
        CancellationToken ct)
    {
        var created = await service.CreateAsync(request, ct);
        return TypedResults.Created($"/api/admin/blocked-slots/{created.Id}", created);
    }

    private static async Task<NoContent> DeleteAsync(
        Guid id,
        IBlockedSlotService service,
        CancellationToken ct)
    {
        await service.DeleteAsync(id, ct);
        return TypedResults.NoContent();
    }
}
