using MawidFlow.Api.Security;
using MawidFlow.Application.Scheduling;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Scheduling;

/// <summary>
/// Minimal API endpoint for querying available public appointment slots (<c>GET /api/public/slots</c>).
/// </summary>
public static class PublicSlotEndpoints
{
    public static WebApplication MapPublicSlotEndpoints(this WebApplication app)
    {
        app.MapGet("/api/public/slots", GetPublicSlotsAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.PublicSlots)
            .WithTags("Scheduling")
            .WithName("GetPublicSlots")
            .WithSummary("Get available public appointment slots for a service, provider, and business-local date")
            .Produces<PublicSlotsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    private static async Task<Ok<PublicSlotsResponse>> GetPublicSlotsAsync(
        Guid serviceId,
        Guid providerId,
        string? date,
        IPublicSlotService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.GetPublicSlotsAsync(serviceId, providerId, date ?? string.Empty, ct));
}
