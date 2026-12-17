using MawidFlow.Api.Security;
using MawidFlow.Application.Booking;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;

namespace MawidFlow.Api.Booking;

/// <summary>
/// Minimal API endpoints for public appointment booking, lookup, and self-cancellation (<c>/api/public/bookings/*</c>).
/// </summary>
public static class PublicBookingEndpoints
{
    public static WebApplication MapPublicBookingEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/public/bookings")
            .WithTags("PublicBooking");

        group.MapPost(string.Empty, CreateAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.PublicBooking)
            .WithRequestValidation<CreatePublicBookingRequest>()
            .WithName("CreatePublicBooking")
            .WithSummary("Create a new public appointment booking")
            .Produces<CreatePublicBookingResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/lookup", LookupAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.ManageLookup)
            .WithRequestValidation<LookupPublicBookingRequest>()
            .WithName("LookupPublicBooking")
            .WithSummary("Look up a booking by reference code and last 4 phone digits")
            .Produces<PublicBookingLookupResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/{referenceCode}/cancel", CancelAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.ManageLookup)
            .WithRequestValidation<CancelPublicBookingRequest>()
            .WithName("CancelPublicBooking")
            .WithSummary("Self-cancel an appointment before the business cancellation cutoff")
            .Produces<CancelPublicBookingResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    private static async Task<Created<CreatePublicBookingResponse>> CreateAsync(
        CreatePublicBookingRequest request,
        [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
        IPublicBookingService service,
        CancellationToken ct)
    {
        var created = await service.CreateAsync(request, idempotencyKey, ct);
        return TypedResults.Created($"/manage/{created.ReferenceCode}", created);
    }

    private static async Task<Ok<PublicBookingLookupResponse>> LookupAsync(
        LookupPublicBookingRequest request,
        IPublicBookingService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.LookupAsync(request, ct));

    private static async Task<Ok<CancelPublicBookingResponse>> CancelAsync(
        string referenceCode,
        CancelPublicBookingRequest request,
        IPublicBookingService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.CancelAsync(referenceCode, request, ct));
}
