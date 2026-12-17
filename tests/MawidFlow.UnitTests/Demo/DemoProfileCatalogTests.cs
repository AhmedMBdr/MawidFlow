using System.Text.RegularExpressions;
using MawidFlow.Application.Demo;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Demo;
using MawidFlow.Infrastructure.Notifications;
using Xunit;

namespace MawidFlow.UnitTests.Demo;

public sealed partial class DemoProfileCatalogTests
{
    private static readonly DateTime DefaultNowUtc = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);
    private const string PublicBaseUrl = "https://demo.mawidflow.test";

    [GeneratedRegex("^MWF-[0-9]{4}-[0-9]{4}$")]
    private static partial Regex ReferenceCodeRegex();

    [Theory]
    [InlineData(DemoProfile.Cairo, "Africa/Cairo", "EGP", 12, 36, "+20")]
    [InlineData(DemoProfile.Riyadh, "Asia/Riyadh", "SAR", 24, 30, "+966")]
    public void Build_CairoAndRiyadh_MatchesExactFr075ProfileSettingsAndCounts(
        DemoProfile profile,
        string expectedTimeZoneId,
        string expectedCurrency,
        int expectedCutoffHours,
        int expectedWorkingHourCount,
        string expectedPhonePrefix)
    {
        var renderer = new TemplateRenderer();
        var dataset = DemoProfileCatalog.Build(profile, DefaultNowUtc, renderer, PublicBaseUrl);

        // Settings
        Assert.Equal(1, dataset.Settings.Id);
        Assert.Equal(expectedTimeZoneId, dataset.Settings.TimeZoneId);
        Assert.Equal(expectedCurrency, dataset.Settings.Currency);
        Assert.Equal("ar", dataset.Settings.DefaultLocale);
        Assert.Equal(expectedCutoffHours, dataset.Settings.CancellationCutoffHours);
        Assert.Equal(TerminologyPreset.DoctorPatient, dataset.Settings.TerminologyPreset);
        Assert.Equal("#0F766E", dataset.Settings.PrimaryColor);
        Assert.StartsWith(expectedPhonePrefix, dataset.Settings.WhatsAppNumber, StringComparison.Ordinal);

        // WorkingHours
        Assert.Equal(expectedWorkingHourCount, dataset.WorkingHours.Count);
        var expectedDays = profile == DemoProfile.Cairo
            ? new short[] { 6, 0, 1, 2, 3, 4 }
            : new short[] { 0, 1, 2, 3, 4 };
        Assert.Equal(expectedDays.Order(), dataset.WorkingHours.Select(w => w.DayOfWeek).Distinct().Order());

        // Providers
        Assert.Equal(3, dataset.Providers.Count);
        var drSara = Assert.Single(dataset.Providers, p => p.Id == DemoIds.DrSaraProviderId);
        Assert.Equal(DemoIds.DrSaraUserId, drSara.UserId);
        Assert.Equal("Dermatology", drSara.SpecialtyEn);

        var drOmar = Assert.Single(dataset.Providers, p => p.Id == DemoIds.DrOmarProviderId);
        Assert.Null(drOmar.UserId);
        Assert.Equal("Dentistry", drOmar.SpecialtyEn);

        var drLayla = Assert.Single(dataset.Providers, p => p.Id == DemoIds.DrLaylaProviderId);
        Assert.Null(drLayla.UserId);
        Assert.Equal("Physiotherapy", drLayla.SpecialtyEn);

        // Services
        Assert.Equal(6, dataset.Services.Count);
        Assert.Equal(15, dataset.Services.Min(s => s.DurationMinutes));
        Assert.Equal(60, dataset.Services.Max(s => s.DurationMinutes));
        Assert.Equal(0, dataset.Services.Min(s => s.BufferMinutes));
        Assert.Equal(15, dataset.Services.Max(s => s.BufferMinutes));
        foreach (var service in dataset.Services)
        {
            Assert.Contains(dataset.ProviderServices, ps => ps.ServiceId == service.Id);
        }

        // BlockedTimeSlots
        var block = Assert.Single(dataset.BlockedTimeSlots);
        Assert.Null(block.ProviderId);
        Assert.True(block.EndUtc > block.StartUtc);
        Assert.Equal(DateTimeKind.Utc, block.StartUtc.Kind);
        Assert.Equal(DateTimeKind.Utc, block.EndUtc.Kind);

        // Customers
        Assert.Equal(25, dataset.Customers.Count);
        Assert.Equal(25, dataset.Customers.Select(c => c.PhoneNormalized).Distinct(StringComparer.Ordinal).Count());
        Assert.All(dataset.Customers, c => Assert.StartsWith(expectedPhonePrefix, c.PhoneNormalized, StringComparison.Ordinal));
        var noShowByCustomer = dataset.Appointments
            .Where(a => a.Status == AppointmentStatus.NoShow)
            .GroupBy(a => a.CustomerId)
            .ToDictionary(g => g.Key, g => g.Count());
        foreach (var customer in dataset.Customers)
        {
            var expectedNoShows = noShowByCustomer.GetValueOrDefault(customer.Id, 0);
            Assert.Equal(expectedNoShows, customer.NoShowCount);
        }

        // Appointments
        Assert.Equal(60, dataset.Appointments.Count);
        Assert.Equal(60, dataset.Appointments.Select(a => a.ReferenceCode).Distinct(StringComparer.Ordinal).Count());
        var tz = TimeZoneInfo.FindSystemTimeZoneById(expectedTimeZoneId);
        var today = BusinessTimeConverter.ToBusinessLocalDate(DefaultNowUtc, tz);

        foreach (var appt in dataset.Appointments)
        {
            Assert.Matches(ReferenceCodeRegex(), appt.ReferenceCode);
            Assert.Equal(DateTimeKind.Utc, appt.StartUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, appt.EndUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, appt.BufferEndUtc.Kind);
            Assert.True(appt.EndUtc > appt.StartUtc);
            Assert.True(appt.BufferEndUtc >= appt.EndUtc);
            Assert.True(appt.BufferEndUtc - appt.StartUtc <= TimeSpan.FromHours(10));
            Assert.Equal(appt.Status == AppointmentStatus.Cancelled, appt.CancelledAtUtc is not null);

            var localDate = BusinessTimeConverter.ToBusinessLocalDate(appt.StartUtc, tz);
            Assert.InRange(localDate, today.AddDays(-3), today.AddDays(7));

            if (localDate < today)
            {
                Assert.True(
                    appt.Status is AppointmentStatus.Completed or AppointmentStatus.Cancelled or AppointmentStatus.NoShow,
                    $"Past appointment {appt.ReferenceCode} has non-terminal status {appt.Status}.");
            }
        }

        var todayAppointments = dataset.Appointments
            .Where(a => BusinessTimeConverter.ToBusinessLocalDate(a.StartUtc, tz) == today)
            .ToList();
        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.Pending);
        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.Confirmed);
        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.CheckedIn);
        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.Completed);
        Assert.True(todayAppointments.Count(a => a.ProviderId == DemoIds.DrSaraProviderId) >= 3);

        AssertNoActiveOverlaps(dataset.Appointments, block);

        // NotificationLogs
        Assert.DoesNotContain(dataset.NotificationLogs, n => n.Status == NotificationStatus.Pending);
        Assert.DoesNotContain(dataset.NotificationLogs, n =>
            n.Channel == NotificationChannel.Email && n.TemplateKey == NotificationTemplateKey.AppointmentReminder);

        var sentEmail = dataset.NotificationLogs.FirstOrDefault(n =>
            n.Channel == NotificationChannel.Email && n.Status == NotificationStatus.Sent);
        Assert.NotNull(sentEmail);
        Assert.NotNull(sentEmail.SentAtUtc);
        Assert.False(string.IsNullOrWhiteSpace(sentEmail.Subject));
        Assert.False(string.IsNullOrWhiteSpace(sentEmail.Body));

        var failedEmail = dataset.NotificationLogs.FirstOrDefault(n =>
            n.Channel == NotificationChannel.Email && n.Status == NotificationStatus.Failed);
        Assert.NotNull(failedEmail);
        Assert.True(failedEmail.AttemptCount >= 1);
        Assert.False(string.IsNullOrWhiteSpace(failedEmail.LastError));
        Assert.Null(failedEmail.SentAtUtc);

        Assert.Contains(dataset.NotificationLogs, n =>
            n.Channel == NotificationChannel.Email && n.Status == NotificationStatus.Suppressed);
        Assert.Contains(dataset.NotificationLogs, n =>
            n.Channel == NotificationChannel.WhatsAppLink && n.Status == NotificationStatus.Generated);
    }

    [Theory]
    [InlineData(DemoProfile.Cairo, 2026, 12, 18)] // Friday
    [InlineData(DemoProfile.Riyadh, 2026, 12, 18)] // Friday
    [InlineData(DemoProfile.Riyadh, 2026, 12, 19)] // Saturday
    public void Build_OnWeekendToday_StillPopulatesActiveTodayQueueForAllStatusesAndDrSara(
        DemoProfile profile,
        int year,
        int month,
        int day)
    {
        var nowUtc = new DateTime(year, month, day, 9, 0, 0, DateTimeKind.Utc);
        var dataset = DemoProfileCatalog.Build(profile, nowUtc, new TemplateRenderer(), PublicBaseUrl);
        var tz = TimeZoneInfo.FindSystemTimeZoneById(dataset.Settings.TimeZoneId);
        var today = BusinessTimeConverter.ToBusinessLocalDate(nowUtc, tz);

        var todayAppointments = dataset.Appointments
            .Where(a => BusinessTimeConverter.ToBusinessLocalDate(a.StartUtc, tz) == today)
            .ToList();

        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.Pending);
        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.Confirmed);
        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.CheckedIn);
        Assert.Contains(todayAppointments, a => a.Status == AppointmentStatus.Completed);
        Assert.True(todayAppointments.Count(a => a.ProviderId == DemoIds.DrSaraProviderId) >= 3);

        AssertNoActiveOverlaps(dataset.Appointments, Assert.Single(dataset.BlockedTimeSlots));
    }

    [Theory]
    [InlineData(2026, 4, 24)] // Cairo 2026 spring-forward
    [InlineData(2026, 10, 29)] // Cairo 2026 fall-back
    public void Build_OnCairo2026DstTransitionDates_ProducesZeroOverlapsAndValidUtcInstants(
        int year,
        int month,
        int day)
    {
        var nowUtc = new DateTime(year, month, day, 8, 0, 0, DateTimeKind.Utc);
        var dataset = DemoProfileCatalog.Build(DemoProfile.Cairo, nowUtc, new TemplateRenderer(), PublicBaseUrl);

        Assert.Equal(60, dataset.Appointments.Count);
        foreach (var appt in dataset.Appointments)
        {
            Assert.Equal(DateTimeKind.Utc, appt.StartUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, appt.EndUtc.Kind);
            Assert.Equal(DateTimeKind.Utc, appt.BufferEndUtc.Kind);
            Assert.True(appt.EndUtc > appt.StartUtc);
            Assert.True(appt.BufferEndUtc >= appt.EndUtc);
        }

        AssertNoActiveOverlaps(dataset.Appointments, Assert.Single(dataset.BlockedTimeSlots));
    }

    [Fact]
    public void Build_IsDeterministic_ProducesIdenticalProviderAndPersonaIdsAcrossProfiles()
    {
        var renderer = new TemplateRenderer();
        var cairo = DemoProfileCatalog.Build(DemoProfile.Cairo, DefaultNowUtc, renderer, PublicBaseUrl);
        var riyadh = DemoProfileCatalog.Build(DemoProfile.Riyadh, DefaultNowUtc, renderer, PublicBaseUrl);

        Assert.Equal(
            cairo.Providers.Select(p => p.Id),
            riyadh.Providers.Select(p => p.Id));
        Assert.Equal(
            DemoIds.DrSaraUserId,
            cairo.Providers.Single(p => p.Id == DemoIds.DrSaraProviderId).UserId);
        Assert.Equal(
            DemoIds.DrSaraUserId,
            riyadh.Providers.Single(p => p.Id == DemoIds.DrSaraProviderId).UserId);

        Assert.Equal(3, DemoProfileCatalog.Personas.Count);
        Assert.Equal(DemoIds.AllPersonaUserIds, DemoProfileCatalog.Personas.Select(p => p.UserId));
    }

    private static void AssertNoActiveOverlaps(
        IReadOnlyList<MawidFlow.Domain.Entities.Appointment> appointments,
        MawidFlow.Domain.Entities.BlockedTimeSlot block)
    {
        var active = appointments
            .Where(a => a.Status is not (AppointmentStatus.Cancelled or AppointmentStatus.NoShow))
            .ToList();

        foreach (var appt in active)
        {
            var overlapsBlock = appt.StartUtc < block.EndUtc && block.StartUtc < appt.BufferEndUtc;
            Assert.False(overlapsBlock, $"Appointment {appt.ReferenceCode} overlaps clinic block.");
        }

        foreach (var group in active.GroupBy(a => a.ProviderId))
        {
            var ordered = group.OrderBy(a => a.StartUtc).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                var prev = ordered[i - 1];
                var curr = ordered[i];
                Assert.True(
                    prev.BufferEndUtc <= curr.StartUtc,
                    $"Provider {group.Key} has overlapping active appointments {prev.ReferenceCode} and {curr.ReferenceCode}.");
            }
        }
    }
}
