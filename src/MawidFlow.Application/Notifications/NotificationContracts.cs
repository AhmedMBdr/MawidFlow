using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Notifications;

/// <summary>
/// Staff request payload to generate and log a WhatsApp click-to-chat notification link for an appointment.
/// </summary>
/// <param name="TemplateKey">Notification template to render in the customer's preferred locale.</param>
public sealed record CreateWhatsAppLinkRequest(NotificationTemplateKey TemplateKey);

/// <summary>
/// Response containing the persisted WhatsApp outbox log identifier and ready-to-open <c>wa.me</c> URL.
/// </summary>
/// <param name="NotificationId">Created <c>NotificationLogs</c> row identifier.</param>
/// <param name="Url">RFC 3986 percent-encoded <c>https://wa.me/...</c> URL.</param>
public sealed record WhatsAppLinkResponse(Guid NotificationId, string Url);

/// <summary>
/// Query filters and pagination parameters for listing notification outbox records (<c>GET /api/admin/notifications</c>).
/// </summary>
/// <param name="Channel">Optional channel filter (<c>Email</c> or <c>WhatsAppLink</c>).</param>
/// <param name="Status">Optional delivery/lifecycle status filter.</param>
/// <param name="FromUtc">Optional inclusive UTC start bound on <c>CreatedAtUtc</c>.</param>
/// <param name="ToUtc">Optional inclusive UTC end bound on <c>CreatedAtUtc</c>.</param>
/// <param name="Page">1-based page number (default <c>1</c>).</param>
/// <param name="PageSize">Page size between 1 and 100 (default <c>25</c>).</param>
public sealed record NotificationListQuery(
    NotificationChannel? Channel,
    NotificationStatus? Status,
    DateTime? FromUtc,
    DateTime? ToUtc,
    int Page = 1,
    int PageSize = 25);

/// <summary>
/// Administrative outbox projection for a single email or WhatsApp notification log entry.
/// </summary>
/// <param name="Id">Notification log identifier.</param>
/// <param name="AppointmentId">Associated appointment identifier.</param>
/// <param name="ReferenceCode">Human-readable appointment reference code.</param>
/// <param name="Channel">Notification delivery channel.</param>
/// <param name="TemplateKey">Template used to render the notification.</param>
/// <param name="Recipient">Masked recipient email address or phone number.</param>
/// <param name="Status">Current delivery/lifecycle status.</param>
/// <param name="AttemptCount">Number of email delivery attempts performed.</param>
/// <param name="LastError">Most recent sanitized delivery error, if any.</param>
/// <param name="CreatedAtUtc">UTC timestamp when the outbox row was created.</param>
/// <param name="SentAtUtc">UTC timestamp when the email was sent, if applicable.</param>
/// <param name="Url">WhatsApp <c>wa.me</c> URL when <paramref name="Channel"/> is <c>WhatsAppLink</c>; otherwise <c>null</c>.</param>
public sealed record NotificationItemResponse(
    Guid Id,
    Guid AppointmentId,
    string ReferenceCode,
    NotificationChannel Channel,
    NotificationTemplateKey TemplateKey,
    string Recipient,
    NotificationStatus Status,
    short AttemptCount,
    string? LastError,
    DateTime CreatedAtUtc,
    DateTime? SentAtUtc,
    string? Url);

/// <summary>
/// Paginated response returned by <c>GET /api/admin/notifications</c>.
/// </summary>
/// <param name="Items">Matching outbox entries for the requested page, ordered newest first.</param>
/// <param name="Page">Current 1-based page number.</param>
/// <param name="PageSize">Configured page size.</param>
/// <param name="Total">Total number of matching outbox rows.</param>
public sealed record NotificationListResponse(
    IReadOnlyList<NotificationItemResponse> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>
/// Summary returned by the hourly internal notification sweep and purge endpoint (<c>POST /api/internal/notifications/sweep</c>).
/// </summary>
/// <param name="Enqueued">Number of due pending email notification IDs enqueued for dispatch.</param>
/// <param name="Purged">Number of expired notification log rows deleted (older than 90 days).</param>
/// <param name="PurgedRefreshTokens">Number of expired refresh tokens deleted (older than 30 days).</param>
public sealed record NotificationSweepResponse(
    int Enqueued,
    int Purged,
    int PurgedRefreshTokens);

/// <summary>
/// Retry backoff schedule for failed email notification dispatch attempts (<c>FR-055</c>).
/// </summary>
public static class NotificationBackoff
{
    private static readonly TimeSpan[] Delays =
    [
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2),
        TimeSpan.FromHours(6)
    ];

    /// <summary>
    /// Returns the retry delay for a 1-based <paramref name="attemptNumber"/> (<c>1m, 5m, 30m, 2h, 6h</c>, clamped to <c>6h</c>).
    /// </summary>
    public static TimeSpan GetDelay(int attemptNumber)
    {
        var index = Math.Clamp(attemptNumber - 1, 0, Delays.Length - 1);
        return Delays[index];
    }
}
