using System.Globalization;
using System.Text.RegularExpressions;
using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Notifications;
using Xunit;

namespace MawidFlow.UnitTests.Infrastructure;

public sealed partial class TemplateRendererTests
{
    private readonly TemplateRenderer _sut = new();

    private static TemplateRenderContext CreateContext(
        TerminologyPreset preset = TerminologyPreset.DoctorPatient,
        string? businessNameEn = null,
        string? serviceNameEn = null,
        string? customerName = null,
        string? cancellationReason = "Patient requested cancellation",
        DateTime? previousStartUtc = null) =>
        new(
            BusinessNameAr: "عيادة النور",
            BusinessNameEn: businessNameEn ?? "Al-Noor Clinic",
            PrimaryColor: "#0F766E",
            TimeZoneId: "Africa/Cairo",
            Currency: "EGP",
            TerminologyPreset: preset,
            CustomerName: customerName ?? "Sara Ahmed",
            CustomerPhoneNormalized: "+201001234567",
            ProviderNameAr: "د. كريم منصور",
            ProviderNameEn: "Dr. Karim Mansour",
            ServiceNameAr: "كشف باطنة",
            ServiceNameEn: serviceNameEn ?? "Internal Medicine Consultation",
            ReferenceCode: "MWF-2026-4821",
            StartUtc: new DateTime(2026, 3, 15, 10, 30, 0, DateTimeKind.Utc), // 12:30 in Africa/Cairo (UTC+2 in March)
            EndUtc: new DateTime(2026, 3, 15, 11, 0, 0, DateTimeKind.Utc),
            PriceSnapshot: 500m,
            ManageUrl: "https://clinic.example.com/manage/MWF-2026-4821?token=abc",
            CancellationReason: cancellationReason,
            PreviousStartUtc: previousStartUtc ?? new DateTime(2026, 3, 14, 9, 0, 0, DateTimeKind.Utc)); // 11:00 in Africa/Cairo

    [GeneratedRegex(@"[\u0660-\u0669\u06F0-\u06F9]")]
    private static partial Regex ArabicIndicDigitsRegex();

    [Theory]
    [InlineData(NotificationTemplateKey.BookingCreated, "en", "Booking Received")]
    [InlineData(NotificationTemplateKey.BookingCreated, "ar", "تم استلام الحجز")]
    [InlineData(NotificationTemplateKey.BookingConfirmed, "en", "Booking Confirmed")]
    [InlineData(NotificationTemplateKey.BookingConfirmed, "ar", "تم تأكيد الحجز")]
    [InlineData(NotificationTemplateKey.BookingRescheduled, "en", "Booking Rescheduled")]
    [InlineData(NotificationTemplateKey.BookingRescheduled, "ar", "تم تغيير موعد الحجز")]
    [InlineData(NotificationTemplateKey.BookingCancelled, "en", "Booking Cancelled")]
    [InlineData(NotificationTemplateKey.BookingCancelled, "ar", "تم إلغاء الحجز")]
    public void RenderEmail_ShouldRenderAll8BilingualSnapshots(
        NotificationTemplateKey templateKey,
        string locale,
        string expectedSubjectPrefix)
    {
        var context = CreateContext();

        var rendered = _sut.RenderEmail(templateKey, locale, context);

        Assert.StartsWith(expectedSubjectPrefix, rendered.Subject, StringComparison.Ordinal);
        Assert.True(rendered.Subject.Length <= 200);
        Assert.Contains("MWF-2026-4821", rendered.Subject, StringComparison.Ordinal);

        var expectedHtmlOpen = locale == "ar"
            ? "<html lang=\"ar\" dir=\"rtl\">"
            : "<html lang=\"en\" dir=\"ltr\">";
        Assert.Contains(expectedHtmlOpen, rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains($"dir=\"{(locale == "ar" ? "rtl" : "ltr")}\"", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("2026-03-15 12:30", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.DoesNotMatch(ArabicIndicDigitsRegex(), rendered.HtmlBody);

        Assert.Contains("MWF-2026-4821", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("EGP 500.00", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains(context.ManageUrl, rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains(context.CustomerName, rendered.HtmlBody, StringComparison.Ordinal);

        if (locale == "en")
        {
            Assert.Contains(context.BusinessNameEn, rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains(context.ServiceNameEn, rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains(context.ProviderNameEn, rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("Doctor", rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("Patient", rendered.HtmlBody, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(context.BusinessNameAr, rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains(context.ServiceNameAr, rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains(context.ProviderNameAr, rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("طبيب", rendered.HtmlBody, StringComparison.Ordinal);
            Assert.Contains("مريض", rendered.HtmlBody, StringComparison.Ordinal);
        }

        if (templateKey == NotificationTemplateKey.BookingRescheduled)
        {
            Assert.Contains("2026-03-14 11:00", rendered.HtmlBody, StringComparison.Ordinal);
        }

        if (templateKey == NotificationTemplateKey.BookingCancelled)
        {
            Assert.Contains("Patient requested cancellation", rendered.HtmlBody, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(NotificationTemplateKey.BookingCreated, "en")]
    [InlineData(NotificationTemplateKey.BookingCreated, "ar")]
    [InlineData(NotificationTemplateKey.BookingConfirmed, "en")]
    [InlineData(NotificationTemplateKey.BookingConfirmed, "ar")]
    [InlineData(NotificationTemplateKey.BookingRescheduled, "en")]
    [InlineData(NotificationTemplateKey.BookingRescheduled, "ar")]
    [InlineData(NotificationTemplateKey.BookingCancelled, "en")]
    [InlineData(NotificationTemplateKey.BookingCancelled, "ar")]
    [InlineData(NotificationTemplateKey.AppointmentReminder, "en")]
    [InlineData(NotificationTemplateKey.AppointmentReminder, "ar")]
    public void RenderWhatsApp_ShouldRenderAll10BilingualSnapshotsWithRoundTripUrl(
        NotificationTemplateKey templateKey,
        string locale)
    {
        var context = CreateContext();

        var rendered = _sut.RenderWhatsApp(templateKey, locale, context);

        Assert.Contains("MWF-2026-4821", rendered.Message, StringComparison.Ordinal);
        Assert.Contains("2026-03-15 12:30", rendered.Message, StringComparison.Ordinal);
        Assert.DoesNotMatch(ArabicIndicDigitsRegex(), rendered.Message);

        if (locale == "en")
        {
            Assert.Contains(context.BusinessNameEn, rendered.Message, StringComparison.Ordinal);
            Assert.Contains(context.ServiceNameEn, rendered.Message, StringComparison.Ordinal);
            Assert.Contains(context.ProviderNameEn, rendered.Message, StringComparison.Ordinal);
            Assert.Contains("Doctor", rendered.Message, StringComparison.Ordinal);
            Assert.Contains("Patient", rendered.Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Contains(context.BusinessNameAr, rendered.Message, StringComparison.Ordinal);
            Assert.Contains(context.ServiceNameAr, rendered.Message, StringComparison.Ordinal);
            Assert.Contains(context.ProviderNameAr, rendered.Message, StringComparison.Ordinal);
            Assert.Contains("طبيب", rendered.Message, StringComparison.Ordinal);
            Assert.Contains("مريض", rendered.Message, StringComparison.Ordinal);
        }

        if (templateKey == NotificationTemplateKey.BookingRescheduled)
        {
            Assert.Contains("2026-03-14 11:00", rendered.Message, StringComparison.Ordinal);
        }

        if (templateKey == NotificationTemplateKey.BookingCancelled)
        {
            Assert.Contains("Patient requested cancellation", rendered.Message, StringComparison.Ordinal);
        }

        const string expectedPrefix = "https://wa.me/201001234567?text=";
        Assert.StartsWith(expectedPrefix, rendered.WhatsAppUrl, StringComparison.Ordinal);

        var queryText = rendered.WhatsAppUrl[expectedPrefix.Length..];
        Assert.Equal(rendered.Message, Uri.UnescapeDataString(queryText));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public void RenderEmail_AppointmentReminder_ShouldThrowInvalidOperationException(string locale)
    {
        var context = CreateContext();

        Assert.Throws<InvalidOperationException>(() =>
            _sut.RenderEmail(NotificationTemplateKey.AppointmentReminder, locale, context));
    }

    [Theory]
    [InlineData(TerminologyPreset.DoctorPatient, "en", "Doctor", "Patient")]
    [InlineData(TerminologyPreset.DoctorPatient, "ar", "طبيب", "مريض")]
    [InlineData(TerminologyPreset.SpecialistClient, "en", "Specialist", "Client")]
    [InlineData(TerminologyPreset.SpecialistClient, "ar", "أخصائي", "عميل")]
    [InlineData(TerminologyPreset.ConsultantGuest, "en", "Consultant", "Guest")]
    [InlineData(TerminologyPreset.ConsultantGuest, "ar", "مستشار", "ضيف")]
    public void RenderEmailAndWhatsApp_ShouldApplyAllTerminologyPresets(
        TerminologyPreset preset,
        string locale,
        string expectedProviderLabel,
        string expectedCustomerLabel)
    {
        var context = CreateContext(preset: preset);

        var email = _sut.RenderEmail(NotificationTemplateKey.BookingConfirmed, locale, context);
        var whatsapp = _sut.RenderWhatsApp(NotificationTemplateKey.BookingConfirmed, locale, context);

        Assert.Contains(expectedProviderLabel, email.HtmlBody, StringComparison.Ordinal);
        Assert.Contains(expectedCustomerLabel, email.HtmlBody, StringComparison.Ordinal);
        Assert.Contains(expectedProviderLabel, whatsapp.Message, StringComparison.Ordinal);
        Assert.Contains(expectedCustomerLabel, whatsapp.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderEmail_ShouldHtmlEncodeUntrustedInputsAgainstXss()
    {
        var context = CreateContext(
            customerName: "<b>Ali</b> & \"Co\"",
            cancellationReason: "<script>alert(1)</script>");

        var rendered = _sut.RenderEmail(NotificationTemplateKey.BookingCancelled, "en", context);

        Assert.DoesNotContain("<script>", rendered.HtmlBody, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("&lt;b&gt;Ali&lt;/b&gt; &amp; &quot;Co&quot;", rendered.HtmlBody, StringComparison.Ordinal);
        Assert.Contains("&lt;script&gt;alert(1)&lt;/script&gt;", rendered.HtmlBody, StringComparison.Ordinal);
    }

    [Fact]
    public void RenderEmail_WithLongBusinessAndServiceNames_ShouldCapSubjectAt200Characters()
    {
        var longBusiness = new string('B', 100);
        var longService = new string('S', 150);
        var context = CreateContext(businessNameEn: longBusiness, serviceNameEn: longService);

        var rendered = _sut.RenderEmail(NotificationTemplateKey.BookingConfirmed, "en", context);

        Assert.True(rendered.Subject.Length <= 200);
        Assert.Equal(200, rendered.Subject.Length);
    }

    [Fact]
    public void RenderEmailAndWhatsApp_WithUnsupportedLocale_ShouldThrowArgumentOutOfRangeException()
    {
        var context = CreateContext();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _sut.RenderEmail(NotificationTemplateKey.BookingCreated, "fr", context));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _sut.RenderWhatsApp(NotificationTemplateKey.BookingCreated, "fr", context));
    }
}
