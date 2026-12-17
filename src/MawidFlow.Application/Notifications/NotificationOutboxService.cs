using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Application.Notifications;

/// <summary>
/// Application service managing administrative WhatsApp links, notification outbox queries,
/// manual email retries, opened-link tracking, and hourly cron sweeps.
/// </summary>
public sealed class NotificationOutboxService(
    INotificationOutboxStore store,
    IBusinessSettingsService settingsService,
    ITemplateRenderer templateRenderer,
    INotificationQueue notificationQueue,
    TimeProvider timeProvider,
    MawidFlowOptions options) : INotificationOutboxService
{
    public async Task<WhatsAppLinkResponse> CreateWhatsAppLinkAsync(
        Guid appointmentId,
        CreateWhatsAppLinkRequest request,
        CancellationToken ct = default)
    {
        if (!Enum.IsDefined(request.TemplateKey))
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["templateKey"] = ["TEMPLATE_KEY_INVALID"] }));
        }

        var appointment = await store.GetAppointmentForWhatsAppAsync(appointmentId, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        var settings = await settingsService.GetCurrentAsync(ct);
        var locale = appointment.CustomerPreferredLocale is "ar" or "en"
            ? appointment.CustomerPreferredLocale
            : settings.DefaultLocale;

        var manageUrl = BuildManageUrl(options.PublicBaseUrl, appointment.ReferenceCode);
        var renderContext = new TemplateRenderContext(
            settings.NameAr,
            settings.NameEn,
            settings.PrimaryColor,
            settings.TimeZoneId,
            settings.Currency,
            settings.TerminologyPreset,
            appointment.CustomerName,
            appointment.CustomerPhoneNormalized,
            appointment.ProviderNameAr,
            appointment.ProviderNameEn,
            appointment.ServiceNameAr,
            appointment.ServiceNameEn,
            appointment.ReferenceCode,
            EnsureUtc(appointment.StartUtc),
            EnsureUtc(appointment.EndUtc),
            appointment.PriceSnapshot,
            manageUrl,
            appointment.CancellationReason);

        var rendered = templateRenderer.RenderWhatsApp(request.TemplateKey, locale, renderContext);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;

        var log = new NotificationLog
        {
            Id = EntityId.New(),
            AppointmentId = appointment.AppointmentId,
            CustomerId = appointment.CustomerId,
            Channel = NotificationChannel.WhatsAppLink,
            TemplateKey = request.TemplateKey,
            Locale = locale,
            Recipient = appointment.CustomerPhoneNormalized,
            Subject = null,
            Body = rendered.WhatsAppUrl,
            Status = NotificationStatus.Generated,
            AttemptCount = 0,
            NextAttemptAtUtc = null,
            CreatedAtUtc = nowUtc
        };

        await store.AddNotificationAsync(log, ct);
        await store.SaveChangesAsync(ct);

        return new WhatsAppLinkResponse(log.Id, rendered.WhatsAppUrl);
    }

    public async Task<NotificationListResponse> ListAsync(
        NotificationListQuery query,
        CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();

        if (query.Channel.HasValue && !Enum.IsDefined(query.Channel.Value))
        {
            errors["channel"] = ["CHANNEL_INVALID"];
        }

        if (query.Status.HasValue && !Enum.IsDefined(query.Status.Value))
        {
            errors["status"] = ["STATUS_INVALID"];
        }

        if (query.Page < 1)
        {
            errors["page"] = ["PAGE_INVALID"];
        }

        if (query.PageSize is < 1 or > 100)
        {
            errors["pageSize"] = ["RANGE_1_100"];
        }

        var normalizedFrom = query.FromUtc.HasValue ? NormalizeUtc(query.FromUtc.Value) : (DateTime?)null;
        var normalizedTo = query.ToUtc.HasValue ? NormalizeUtc(query.ToUtc.Value) : (DateTime?)null;

        if (normalizedFrom.HasValue && normalizedTo.HasValue && normalizedFrom.Value > normalizedTo.Value)
        {
            errors["toUtc"] = ["END_BEFORE_START"];
        }

        if (errors.Count > 0)
        {
            throw new DomainException(DomainErrors.ValidationFailed(errors));
        }

        var normalizedQuery = query with
        {
            FromUtc = normalizedFrom,
            ToUtc = normalizedTo
        };

        var page = await store.ListAsync(normalizedQuery, ct);
        var items = new NotificationItemResponse[page.Items.Count];
        for (var i = 0; i < page.Items.Count; i++)
        {
            items[i] = ToItemResponse(page.Items[i]);
        }

        return new NotificationListResponse(items, query.Page, query.PageSize, page.Total);
    }

    public async Task<NotificationItemResponse> RetryAsync(Guid id, CancellationToken ct = default)
    {
        var record = await store.GetForUpdateAsync(id, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        var log = record.Log;
        if (log.Channel != NotificationChannel.Email || log.Status != NotificationStatus.Failed)
        {
            throw new DomainException(DomainErrors.InvalidTransition(
                "Only failed email notifications can be retried."));
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        log.Status = NotificationStatus.Pending;
        log.AttemptCount = 0;
        log.NextAttemptAtUtc = nowUtc;
        log.LastError = null;

        await store.SaveChangesAsync(ct);
        await notificationQueue.EnqueueAsync(log.Id, ct);

        return new NotificationItemResponse(
            log.Id,
            log.AppointmentId,
            record.ReferenceCode,
            log.Channel,
            log.TemplateKey,
            ContactMasker.MaskEmail(log.Recipient),
            log.Status,
            log.AttemptCount,
            log.LastError,
            EnsureUtc(log.CreatedAtUtc),
            log.SentAtUtc.HasValue ? EnsureUtc(log.SentAtUtc.Value) : null,
            Url: null);
    }

    public async Task MarkOpenedAsync(Guid id, CancellationToken ct = default)
    {
        var record = await store.GetForUpdateAsync(id, ct)
            ?? throw new DomainException(DomainErrors.NotFound());

        var log = record.Log;
        if (log.Channel != NotificationChannel.WhatsAppLink)
        {
            throw new DomainException(DomainErrors.InvalidTransition(
                "Only WhatsApp link notifications can be marked opened."));
        }

        if (log.Status != NotificationStatus.Opened)
        {
            log.Status = NotificationStatus.Opened;
            await store.SaveChangesAsync(ct);
        }
    }

    public async Task<NotificationSweepResponse> SweepAsync(CancellationToken ct = default)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var dueIds = await store.LoadDuePendingEmailIdsAsync(nowUtc, ct);

        foreach (var id in dueIds)
        {
            await notificationQueue.EnqueueAsync(id, ct);
        }

        var (purgedLogs, purgedRefreshTokens) = await store.PurgeExpiredAsync(nowUtc, ct);
        return new NotificationSweepResponse(dueIds.Count, purgedLogs, purgedRefreshTokens);
    }

    private static NotificationItemResponse ToItemResponse(NotificationOutboxItemData item) =>
        new(
            item.Id,
            item.AppointmentId,
            item.ReferenceCode,
            item.Channel,
            item.TemplateKey,
            item.Channel == NotificationChannel.Email
                ? ContactMasker.MaskEmail(item.Recipient)
                : ContactMasker.MaskPhone(item.Recipient),
            item.Status,
            item.AttemptCount,
            item.LastError,
            EnsureUtc(item.CreatedAtUtc),
            item.SentAtUtc.HasValue ? EnsureUtc(item.SentAtUtc.Value) : null,
            item.Channel == NotificationChannel.WhatsAppLink ? item.Body : null);

    private static string BuildManageUrl(string publicBaseUrl, string referenceCode) =>
        string.IsNullOrWhiteSpace(publicBaseUrl)
            ? $"/manage/{referenceCode}"
            : $"{publicBaseUrl.TrimEnd('/')}/manage/{referenceCode}";

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
