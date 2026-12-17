using System.Globalization;
using System.Net;
using System.Text;
using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;

namespace MawidFlow.Infrastructure.Notifications;

public sealed class TemplateRenderer : ITemplateRenderer
{
    private const int MaxSubjectLength = 200;

    public RenderedEmailTemplate RenderEmail(
        NotificationTemplateKey templateKey,
        string locale,
        TemplateRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ValidateLocale(locale);

        if (templateKey == NotificationTemplateKey.AppointmentReminder)
        {
            throw new InvalidOperationException(
                "AppointmentReminder is only supported on the WhatsAppLink channel.");
        }

        var isArabic = locale == "ar";
        var dir = isArabic ? "rtl" : "ltr";
        var tz = TimeZoneInfo.FindSystemTimeZoneById(context.TimeZoneId);

        var businessName = isArabic ? context.BusinessNameAr : context.BusinessNameEn;
        var serviceName = isArabic ? context.ServiceNameAr : context.ServiceNameEn;
        var providerName = isArabic ? context.ProviderNameAr : context.ProviderNameEn;
        var (providerLabel, customerLabel) = GetTerminology(context.TerminologyPreset, isArabic);

        var startLocal = FormatLocalDateTime(context.StartUtc, tz);
        var previousLocal = context.PreviousStartUtc.HasValue
            ? FormatLocalDateTime(context.PreviousStartUtc.Value, tz)
            : null;
        var priceFormatted = string.Create(
            CultureInfo.InvariantCulture,
            $"{context.Currency} {context.PriceSnapshot:0.00}");

        var (subjectPrefix, heading, intro) = GetEmailCopy(templateKey, isArabic);
        var rawSubject = $"{subjectPrefix} — {businessName} ({context.ReferenceCode}) — {serviceName}";
        var subject = rawSubject.Length > MaxSubjectLength
            ? rawSubject[..MaxSubjectLength]
            : rawSubject;

        var encPrimary = WebUtility.HtmlEncode(context.PrimaryColor);
        var encBusiness = WebUtility.HtmlEncode(businessName);
        var encHeading = WebUtility.HtmlEncode(heading);
        var encIntro = WebUtility.HtmlEncode(intro);
        var encCustomerLabel = WebUtility.HtmlEncode(customerLabel);
        var encCustomer = WebUtility.HtmlEncode(context.CustomerName);
        var encService = WebUtility.HtmlEncode(serviceName);
        var encProviderLabel = WebUtility.HtmlEncode(providerLabel);
        var encProvider = WebUtility.HtmlEncode(providerName);
        var encRef = WebUtility.HtmlEncode(context.ReferenceCode);
        var encStart = WebUtility.HtmlEncode(startLocal);
        var encPrice = WebUtility.HtmlEncode(priceFormatted);
        var encManageUrl = WebUtility.HtmlEncode(context.ManageUrl);

        var sb = new StringBuilder();
        sb.Append($"<!DOCTYPE html><html lang=\"{locale}\" dir=\"{dir}\">")
            .Append("<head><meta charset=\"utf-8\" /></head>")
            .Append($"<body dir=\"{dir}\" style=\"font-family:sans-serif;color:#111111;background:#ffffff;margin:0;padding:24px;\">")
            .Append($"<div style=\"max-width:600px;margin:0 auto;border:1px solid #e5e7eb;border-radius:8px;overflow:hidden;\">")
            .Append($"<div style=\"background:{encPrimary};color:#ffffff;padding:16px 24px;\">")
            .Append($"<h1 style=\"margin:0;font-size:18px;\">{encBusiness}</h1>")
            .Append("</div>")
            .Append("<div style=\"padding:24px;\">")
            .Append($"<h2 style=\"margin:0 0 12px 0;font-size:16px;\">{encHeading}</h2>")
            .Append($"<p style=\"margin:0 0 16px 0;\">{encIntro}</p>")
            .Append("<table style=\"width:100%;border-collapse:collapse;margin-bottom:16px;\">")
            .Append(Row(isArabic ? "رقم المرجع" : "Reference", encRef))
            .Append(Row(encCustomerLabel, encCustomer))
            .Append(Row(isArabic ? "الخدمة" : "Service", encService))
            .Append(Row(encProviderLabel, encProvider))
            .Append(Row(isArabic ? "الموعد" : "Date & Time", encStart));

        if (templateKey == NotificationTemplateKey.BookingRescheduled && previousLocal is not null)
        {
            sb.Append(Row(
                isArabic ? "الموعد السابق" : "Previous Time",
                WebUtility.HtmlEncode(previousLocal)));
        }

        sb.Append(Row(isArabic ? "السعر" : "Price", encPrice));

        if (templateKey == NotificationTemplateKey.BookingCancelled &&
            !string.IsNullOrWhiteSpace(context.CancellationReason))
        {
            sb.Append(Row(
                isArabic ? "سبب الإلغاء" : "Cancellation Reason",
                WebUtility.HtmlEncode(context.CancellationReason)));
        }

        sb.Append("</table>")
            .Append($"<p style=\"margin:16px 0 0 0;\"><a href=\"{encManageUrl}\" style=\"color:{encPrimary};\">")
            .Append(isArabic ? "إدارة الحجز" : "Manage Booking")
            .Append("</a></p>")
            .Append("</div></div></body></html>");

        return new RenderedEmailTemplate(subject, sb.ToString());
    }

    public RenderedWhatsAppTemplate RenderWhatsApp(
        NotificationTemplateKey templateKey,
        string locale,
        TemplateRenderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ValidateLocale(locale);

        var isArabic = locale == "ar";
        var tz = TimeZoneInfo.FindSystemTimeZoneById(context.TimeZoneId);

        var businessName = isArabic ? context.BusinessNameAr : context.BusinessNameEn;
        var serviceName = isArabic ? context.ServiceNameAr : context.ServiceNameEn;
        var providerName = isArabic ? context.ProviderNameAr : context.ProviderNameEn;
        var (providerLabel, customerLabel) = GetTerminology(context.TerminologyPreset, isArabic);

        var startLocal = FormatLocalDateTime(context.StartUtc, tz);
        var previousLocal = context.PreviousStartUtc.HasValue
            ? FormatLocalDateTime(context.PreviousStartUtc.Value, tz)
            : null;
        var priceFormatted = string.Create(
            CultureInfo.InvariantCulture,
            $"{context.Currency} {context.PriceSnapshot:0.00}");

        var header = GetWhatsAppHeader(templateKey, isArabic);
        var sb = new StringBuilder();
        sb.AppendLine($"{businessName} — {header}")
            .AppendLine($"{(isArabic ? "رقم المرجع" : "Ref")}: {context.ReferenceCode}")
            .AppendLine($"{customerLabel}: {context.CustomerName}")
            .AppendLine($"{(isArabic ? "الخدمة" : "Service")}: {serviceName}")
            .AppendLine($"{providerLabel}: {providerName}")
            .AppendLine($"{(isArabic ? "الموعد" : "Time")}: {startLocal}");

        if (templateKey == NotificationTemplateKey.BookingRescheduled && previousLocal is not null)
        {
            sb.AppendLine($"{(isArabic ? "الموعد السابق" : "Previous")}: {previousLocal}");
        }

        sb.AppendLine($"{(isArabic ? "السعر" : "Price")}: {priceFormatted}");

        if (templateKey == NotificationTemplateKey.BookingCancelled &&
            !string.IsNullOrWhiteSpace(context.CancellationReason))
        {
            sb.AppendLine($"{(isArabic ? "السبب" : "Reason")}: {context.CancellationReason}");
        }

        sb.Append($"{(isArabic ? "إدارة الحجز" : "Manage")}: {context.ManageUrl}");

        var message = sb.ToString();
        var digits = PhoneNormalizer.ToWhatsAppDigits(context.CustomerPhoneNormalized);
        var url = $"https://wa.me/{digits}?text={Uri.EscapeDataString(message)}";

        return new RenderedWhatsAppTemplate(message, url);
    }

    private static void ValidateLocale(string locale)
    {
        if (locale is not ("en" or "ar"))
        {
            throw new ArgumentOutOfRangeException(
                nameof(locale),
                locale,
                "Locale must be 'en' or 'ar'.");
        }
    }

    private static string FormatLocalDateTime(DateTime utcInstant, TimeZoneInfo tz)
    {
        var utc = utcInstant.Kind == DateTimeKind.Utc
            ? utcInstant
            : DateTime.SpecifyKind(utcInstant, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        return local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static (string ProviderLabel, string CustomerLabel) GetTerminology(
        TerminologyPreset preset,
        bool isArabic) =>
        (preset, isArabic) switch
        {
            (TerminologyPreset.DoctorPatient, false) => ("Doctor", "Patient"),
            (TerminologyPreset.DoctorPatient, true) => ("طبيب", "مريض"),
            (TerminologyPreset.SpecialistClient, false) => ("Specialist", "Client"),
            (TerminologyPreset.SpecialistClient, true) => ("أخصائي", "عميل"),
            (TerminologyPreset.ConsultantGuest, false) => ("Consultant", "Guest"),
            (TerminologyPreset.ConsultantGuest, true) => ("مستشار", "ضيف"),
            _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "Unsupported terminology preset.")
        };

    private static (string SubjectPrefix, string Heading, string Intro) GetEmailCopy(
        NotificationTemplateKey templateKey,
        bool isArabic) =>
        (templateKey, isArabic) switch
        {
            (NotificationTemplateKey.BookingCreated, false) => (
                "Booking Received",
                "Your booking request has been received",
                "We have received your appointment request with the details below."),
            (NotificationTemplateKey.BookingCreated, true) => (
                "تم استلام الحجز",
                "تم استلام طلب الحجز الخاص بك",
                "لقد استلمنا طلب الموعد الخاص بك بالتفاصيل التالية."),
            (NotificationTemplateKey.BookingConfirmed, false) => (
                "Booking Confirmed",
                "Your appointment is confirmed",
                "Your appointment has been confirmed with the details below."),
            (NotificationTemplateKey.BookingConfirmed, true) => (
                "تم تأكيد الحجز",
                "تم تأكيد موعدك",
                "تم تأكيد موعدك بالتفاصيل التالية."),
            (NotificationTemplateKey.BookingRescheduled, false) => (
                "Booking Rescheduled",
                "Your appointment has been rescheduled",
                "Your appointment time has been updated to the new schedule below."),
            (NotificationTemplateKey.BookingRescheduled, true) => (
                "تم تغيير موعد الحجز",
                "تم تغيير موعد الحجز الخاص بك",
                "تم تحديث موعدك إلى التوقيت الجديد الموضح أدناه."),
            (NotificationTemplateKey.BookingCancelled, false) => (
                "Booking Cancelled",
                "Your appointment has been cancelled",
                "Your appointment has been cancelled. Details are below."),
            (NotificationTemplateKey.BookingCancelled, true) => (
                "تم إلغاء الحجز",
                "تم إلغاء موعدك",
                "تم إلغاء موعدك. التفاصيل موضحة أدناه."),
            _ => throw new ArgumentOutOfRangeException(nameof(templateKey), templateKey, "Unsupported email template.")
        };

    private static string GetWhatsAppHeader(NotificationTemplateKey templateKey, bool isArabic) =>
        (templateKey, isArabic) switch
        {
            (NotificationTemplateKey.BookingCreated, false) => "Booking Received",
            (NotificationTemplateKey.BookingCreated, true) => "تم استلام الحجز",
            (NotificationTemplateKey.BookingConfirmed, false) => "Booking Confirmed",
            (NotificationTemplateKey.BookingConfirmed, true) => "تم تأكيد الحجز",
            (NotificationTemplateKey.BookingRescheduled, false) => "Booking Rescheduled",
            (NotificationTemplateKey.BookingRescheduled, true) => "تم تغيير موعد الحجز",
            (NotificationTemplateKey.BookingCancelled, false) => "Booking Cancelled",
            (NotificationTemplateKey.BookingCancelled, true) => "تم إلغاء الحجز",
            (NotificationTemplateKey.AppointmentReminder, false) => "Appointment Reminder",
            (NotificationTemplateKey.AppointmentReminder, true) => "تذكير بالموعد",
            _ => throw new ArgumentOutOfRangeException(nameof(templateKey), templateKey, "Unsupported template.")
        };

    private static string Row(string label, string value) =>
        $"<tr><td style=\"padding:6px 0;font-weight:600;\">{label}</td><td style=\"padding:6px 0;\">{value}</td></tr>";
}
