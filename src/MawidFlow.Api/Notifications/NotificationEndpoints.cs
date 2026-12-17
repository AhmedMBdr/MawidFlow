using MawidFlow.Api.Security;
using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Enums;
using Microsoft.AspNetCore.Http.HttpResults;

namespace MawidFlow.Api.Notifications;

/// <summary>
/// Minimal API endpoints for administrative outbox management, WhatsApp link generation,
/// and the internal notification cron sweep.
/// </summary>
public static class NotificationEndpoints
{
    public static WebApplication MapNotificationEndpoints(this WebApplication app)
    {
        app.MapPost("/api/admin/appointments/{id:guid}/whatsapp-links", CreateWhatsAppLinkAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithRequestValidation<CreateWhatsAppLinkRequest>()
            .WithTags("Notifications")
            .WithName("CreateWhatsAppLink")
            .WithSummary("Generate and log a localized WhatsApp click-to-chat notification link")
            .Produces<WhatsAppLinkResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        var adminOutbox = app.MapGroup("/api/admin/notifications")
            .WithTags("Notifications");

        adminOutbox.MapGet(string.Empty, ListAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("ListNotifications")
            .WithSummary("List notification outbox logs with optional filters and pagination")
            .Produces<NotificationListResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        adminOutbox.MapPost("/{id:guid}/retry", RetryAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("RetryNotification")
            .WithSummary("Reset a failed email notification to Pending and enqueue it for dispatch")
            .Produces<NotificationItemResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        adminOutbox.MapPost("/{id:guid}/opened", MarkOpenedAsync)
            .RequireAuthorization(AuthorizationPolicies.StaffDesk)
            .WithName("MarkNotificationOpened")
            .WithSummary("Mark a WhatsApp link notification as Opened")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        app.MapPost("/api/internal/notifications/sweep", SweepAsync)
            .AllowAnonymous()
            .RequireRateLimiting(RateLimiterConfig.InternalCron)
            .WithTags("Notifications")
            .WithName("SweepNotifications")
            .WithSummary("Enqueue due pending emails and purge expired logs and refresh tokens")
            .Produces<NotificationSweepResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    private static async Task<Created<WhatsAppLinkResponse>> CreateWhatsAppLinkAsync(
        Guid id,
        CreateWhatsAppLinkRequest request,
        INotificationOutboxService service,
        CancellationToken ct)
    {
        var created = await service.CreateWhatsAppLinkAsync(id, request, ct);
        return TypedResults.Created($"/api/admin/notifications/{created.NotificationId}", created);
    }

    private static async Task<Ok<NotificationListResponse>> ListAsync(
        NotificationChannel? channel,
        NotificationStatus? status,
        DateTime? fromUtc,
        DateTime? toUtc,
        INotificationOutboxService service,
        CancellationToken ct,
        int page = 1,
        int pageSize = 25) =>
        TypedResults.Ok(await service.ListAsync(
            new NotificationListQuery(channel, status, fromUtc, toUtc, page, pageSize),
            ct));

    private static async Task<Ok<NotificationItemResponse>> RetryAsync(
        Guid id,
        INotificationOutboxService service,
        CancellationToken ct) =>
        TypedResults.Ok(await service.RetryAsync(id, ct));

    private static async Task<NoContent> MarkOpenedAsync(
        Guid id,
        INotificationOutboxService service,
        CancellationToken ct)
    {
        await service.MarkOpenedAsync(id, ct);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<NotificationSweepResponse>> SweepAsync(
        HttpContext httpContext,
        IConfiguration configuration,
        INotificationOutboxService service,
        CancellationToken ct)
    {
        CronKeyValidator.EnsureValid(httpContext, configuration["Cron:Key"]);
        return TypedResults.Ok(await service.SweepAsync(ct));
    }
}
