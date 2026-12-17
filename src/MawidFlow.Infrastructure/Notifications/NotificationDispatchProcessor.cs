using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Enums;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace MawidFlow.Infrastructure.Notifications;

public sealed class NotificationDispatchProcessor(
    INotificationDispatchStore store,
    IEmailSender emailSender,
    IOptions<MawidFlowOptions> mawidFlowOptions,
    IOptions<ResendOptions> resendOptions,
    TimeProvider timeProvider,
    ILogger<NotificationDispatchProcessor> logger) : INotificationDispatchProcessor
{
    private const int MaxErrorLength = 1000;
    private const int MaxProviderMessageIdLength = 100;

    public async Task ProcessAsync(Guid notificationLogId, CancellationToken ct = default)
    {
        var log = await store.GetByIdAsync(notificationLogId, ct);
        if (log is null
            || log.Channel != NotificationChannel.Email
            || log.Status != NotificationStatus.Pending)
        {
            return;
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (log.NextAttemptAtUtc.HasValue && log.NextAttemptAtUtc.Value > nowUtc)
        {
            return;
        }

        var appOptions = mawidFlowOptions.Value;
        var resend = resendOptions.Value;

        // Check Demo allowlist before DailyCap so Suppressed emails never consume the daily quota.
        if (appOptions.Demo.Enabled && !resend.IsAllowlisted(log.Recipient))
        {
            log.Status = NotificationStatus.Suppressed;
            log.NextAttemptAtUtc = null;
            log.LastError = null;
            await store.SaveChangesAsync(ct);

            logger.LogInformation("Notification {NotificationLogId} suppressed in demo mode.", log.Id);
            return;
        }

        var utcDayStart = new DateTime(nowUtc.Year, nowUtc.Month, nowUtc.Day, 0, 0, 0, DateTimeKind.Utc);
        var nextUtcDayStart = utcDayStart.AddDays(1);
        var sentToday = await store.CountSentEmailsForUtcDayAsync(utcDayStart, nextUtcDayStart, ct);

        if (sentToday >= appOptions.Email.DailyCap)
        {
            log.NextAttemptAtUtc = nextUtcDayStart;
            await store.SaveChangesAsync(ct);

            logger.LogWarning(
                "Email daily cap ({DailyCap}) reached; deferred notification {NotificationLogId} to {NextAttemptAtUtc}.",
                appOptions.Email.DailyCap,
                log.Id,
                nextUtcDayStart);
            return;
        }

        EmailSendResult result;
        try
        {
            result = await emailSender.SendAsync(
                new EmailMessage(log.Recipient, log.Subject ?? string.Empty, log.Body),
                ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(
                "Email sender threw {ExceptionType} while dispatching notification {NotificationLogId}.",
                ex.GetType().Name,
                log.Id);

            result = new EmailSendResult(
                Succeeded: false,
                Error: $"{ex.GetType().Name}: {ex.Message}");
        }

        if (result.Succeeded)
        {
            log.Status = NotificationStatus.Sent;
            log.SentAtUtc = nowUtc;
            log.ProviderMessageId = NotificationErrorSanitizer.Truncate(
                result.ProviderMessageId,
                MaxProviderMessageIdLength);
            log.AttemptCount = (short)Math.Min(short.MaxValue, log.AttemptCount + 1);
            log.NextAttemptAtUtc = null;
            log.LastError = null;
        }
        else
        {
            var nextAttempt = log.AttemptCount + 1;
            log.AttemptCount = (short)Math.Min(short.MaxValue, nextAttempt);
            log.LastError = NotificationErrorSanitizer.SanitizeAndTruncate(
                result.Error,
                resend.ApiKey,
                MaxErrorLength,
                "Email delivery failed.");

            var maxAttempts = Math.Max(1, appOptions.Email.MaxAttempts);
            if (nextAttempt >= maxAttempts)
            {
                log.Status = NotificationStatus.Failed;
                log.NextAttemptAtUtc = null;
            }
            else
            {
                log.Status = NotificationStatus.Pending;
                log.NextAttemptAtUtc = nowUtc + NotificationBackoff.GetDelay(nextAttempt);
            }
        }

        await store.SaveChangesAsync(ct);
    }
}
