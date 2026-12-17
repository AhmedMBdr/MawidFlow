using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Notifications;

public sealed record TemplateRenderContext(
    string BusinessNameAr,
    string BusinessNameEn,
    string PrimaryColor,
    string TimeZoneId,
    string Currency,
    TerminologyPreset TerminologyPreset,
    string CustomerName,
    string CustomerPhoneNormalized,
    string ProviderNameAr,
    string ProviderNameEn,
    string ServiceNameAr,
    string ServiceNameEn,
    string ReferenceCode,
    DateTime StartUtc,
    DateTime EndUtc,
    decimal PriceSnapshot,
    string ManageUrl,
    string? CancellationReason = null,
    DateTime? PreviousStartUtc = null);

public sealed record RenderedEmailTemplate(string Subject, string HtmlBody);

public sealed record RenderedWhatsAppTemplate(string Message, string WhatsAppUrl);

public interface ITemplateRenderer
{
    RenderedEmailTemplate RenderEmail(
        NotificationTemplateKey templateKey,
        string locale,
        TemplateRenderContext context);

    RenderedWhatsAppTemplate RenderWhatsApp(
        NotificationTemplateKey templateKey,
        string locale,
        TemplateRenderContext context);
}
