using MawidFlow.Application.Notifications;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;

namespace MawidFlow.Infrastructure.Notifications;

/// <summary>
/// Shared helper for rendering and staging transactional appointment notification logs
/// and mapping cached settings snapshots into domain entities.
/// </summary>
internal static class NotificationLogBuilder
{
    public static Guid? AddForAppointment(
        AppDbContext db,
        ITemplateRenderer templateRenderer,
        NotificationTemplateKey templateKey,
        Guid appointmentId,
        Guid customerId,
        string locale,
        string phoneNormalized,
        string? email,
        TemplateRenderContext renderContext,
        DateTime nowUtc)
    {
        var utcNow = EnsureUtc(nowUtc);
        var renderedWhatsApp = templateRenderer.RenderWhatsApp(templateKey, locale, renderContext);
        db.NotificationLogs.Add(new NotificationLog
        {
            Id = EntityId.New(),
            AppointmentId = appointmentId,
            CustomerId = customerId,
            Channel = NotificationChannel.WhatsAppLink,
            TemplateKey = templateKey,
            Locale = locale,
            Recipient = phoneNormalized,
            Subject = null,
            Body = renderedWhatsApp.WhatsAppUrl,
            Status = NotificationStatus.Generated,
            AttemptCount = 0,
            NextAttemptAtUtc = null,
            CreatedAtUtc = utcNow
        });

        if (string.IsNullOrWhiteSpace(email))
        {
            return null;
        }

        var trimmedEmail = email.Trim();
        var renderedEmail = templateRenderer.RenderEmail(templateKey, locale, renderContext);
        var emailLog = new NotificationLog
        {
            Id = EntityId.New(),
            AppointmentId = appointmentId,
            CustomerId = customerId,
            Channel = NotificationChannel.Email,
            TemplateKey = templateKey,
            Locale = locale,
            Recipient = trimmedEmail,
            Subject = renderedEmail.Subject,
            Body = renderedEmail.HtmlBody,
            Status = NotificationStatus.Pending,
            AttemptCount = 0,
            NextAttemptAtUtc = utcNow,
            CreatedAtUtc = utcNow
        };
        db.NotificationLogs.Add(emailLog);
        return emailLog.Id;
    }

    public static BusinessSettings MapSettings(BusinessSettingsSnapshot snapshot) =>
        new()
        {
            NameAr = snapshot.NameAr,
            NameEn = snapshot.NameEn,
            LogoUrl = snapshot.LogoUrl,
            PrimaryColor = snapshot.PrimaryColor,
            TimeZoneId = snapshot.TimeZoneId,
            DefaultLocale = snapshot.DefaultLocale,
            Currency = snapshot.Currency,
            WhatsAppNumber = snapshot.WhatsAppNumber,
            CancellationCutoffHours = snapshot.CancellationCutoffHours,
            TerminologyPreset = snapshot.TerminologyPreset,
            RowVersion = snapshot.RowVersion,
            UpdatedAtUtc = EnsureUtc(snapshot.UpdatedAtUtc)
        };

    public static string BuildManageUrl(string baseUrl, string referenceCode) =>
        string.IsNullOrWhiteSpace(baseUrl)
            ? $"/manage/{referenceCode}"
            : $"{baseUrl.TrimEnd('/')}/manage/{referenceCode}";

    public static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
