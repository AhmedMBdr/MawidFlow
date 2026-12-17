using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Notifications;

/// <summary>
/// Application service managing administrative WhatsApp links, notification outbox queries, manual retries, and cron sweeps.
/// </summary>
public interface INotificationOutboxService
{
    Task<WhatsAppLinkResponse> CreateWhatsAppLinkAsync(Guid appointmentId, CreateWhatsAppLinkRequest request, CancellationToken ct = default);
    Task<NotificationListResponse> ListAsync(NotificationListQuery query, CancellationToken ct = default);
    Task<NotificationItemResponse> RetryAsync(Guid id, CancellationToken ct = default);
    Task MarkOpenedAsync(Guid id, CancellationToken ct = default);
    Task<NotificationSweepResponse> SweepAsync(CancellationToken ct = default);
}

/// <summary>
/// Persistence port backing <see cref="INotificationOutboxService"/> operations and retention purges.
/// </summary>
public interface INotificationOutboxStore
{
    Task<WhatsAppAppointmentData?> GetAppointmentForWhatsAppAsync(Guid appointmentId, CancellationToken ct = default);
    Task AddNotificationAsync(NotificationLog log, CancellationToken ct = default);
    Task<NotificationOutboxPage> ListAsync(NotificationListQuery query, CancellationToken ct = default);
    Task<NotificationOutboxRecord?> GetForUpdateAsync(Guid id, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> LoadDuePendingEmailIdsAsync(DateTime nowUtc, CancellationToken ct = default);
    Task<(int PurgedLogs, int PurgedRefreshTokens)> PurgeExpiredAsync(DateTime nowUtc, CancellationToken ct = default);
}

/// <summary>
/// Background dispatch processor executing demo suppression, daily cap checks, email delivery, and backoff updates.
/// </summary>
public interface INotificationDispatchProcessor
{
    Task ProcessAsync(Guid notificationLogId, CancellationToken ct = default);
}

/// <summary>
/// Consumer side of the bounded post-commit notification queue consumed by the background dispatcher.
/// </summary>
public interface INotificationQueueReader
{
    IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct = default);
}

/// <summary>
/// Persistence port used by <see cref="INotificationDispatchProcessor"/> to load tracked email logs, count UTC-day sends, and persist state updates.
/// </summary>
public interface INotificationDispatchStore
{
    Task<NotificationLog?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<int> CountSentEmailsForUtcDayAsync(DateTime utcDayStart, DateTime nextUtcDayStart, CancellationToken ct = default);
    Task SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>
/// Read-only appointment and customer projection required to render a localized WhatsApp click-to-chat notification link.
/// </summary>
public sealed record WhatsAppAppointmentData(
    Guid AppointmentId,
    Guid CustomerId,
    string ReferenceCode,
    DateTime StartUtc,
    DateTime EndUtc,
    decimal PriceSnapshot,
    string? CancellationReason,
    string CustomerName,
    string CustomerPhoneNormalized,
    string CustomerPreferredLocale,
    string ProviderNameAr,
    string ProviderNameEn,
    string ServiceNameAr,
    string ServiceNameEn);

/// <summary>
/// Unmasked outbox row projection returned by <see cref="INotificationOutboxStore.ListAsync"/> prior to recipient masking.
/// </summary>
public sealed record NotificationOutboxItemData(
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
    string Body);

/// <summary>
/// Paginated outbox query result returned by <see cref="INotificationOutboxStore.ListAsync"/>.
/// </summary>
public sealed record NotificationOutboxPage(
    IReadOnlyList<NotificationOutboxItemData> Items,
    int Total);

/// <summary>
/// Tracked <see cref="NotificationLog"/> entity paired with its appointment reference code for state transitions.
/// </summary>
public sealed record NotificationOutboxRecord(
    NotificationLog Log,
    string ReferenceCode);
