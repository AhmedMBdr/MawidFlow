using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MawidFlow.IntegrationTests.BookingAndNotifications;

[Trait("Category", "BookingAndNotifications")]
public sealed partial class PublicLookupAndCancelTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTime MondaySlotStartUtc = new(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);

    [GeneratedRegex("(\"traceId\"\\s*:\\s*\")[^\"]*(\")", RegexOptions.CultureInvariant)]
    private static partial Regex TraceIdJsonRegex();

    public Task InitializeAsync() => BookingTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    private MawidFlowWebApplicationFactory CreateFactory(
        AdjustableTimeProvider? time = null,
        StubEmailSender? emailSender = null,
        IReferenceCodeGenerator? refGen = null)
    {
        var clock = time ?? new AdjustableTimeProvider(FixedUtcNow);
        var sender = emailSender ?? new StubEmailSender();

        return new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            settings: new Dictionary<string, string?>
            {
                ["MawidFlow:Demo:Enabled"] = "false",
                ["Bootstrap:AdminEmail"] = "bootstrap-admin@mawidflow.test",
                ["Bootstrap:AdminPassword"] = "BootstrapAdmin123!"
            },
            configureServices: services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);

                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);

                if (refGen is not null)
                {
                    services.RemoveAll<IReferenceCodeGenerator>();
                    services.AddSingleton(refGen);
                }
            });
    }

    private static async Task<CreatePublicBookingResponse> CreateBookingAsync(
        HttpClient client,
        Guid serviceId,
        Guid providerId,
        DateTime? startUtc = null,
        string phoneNational = "01001234567",
        string? email = "patient@example.com",
        string locale = "en")
    {
        var req = new CreatePublicBookingRequest(
            ServiceId: serviceId,
            ProviderId: providerId,
            StartUtc: startUtc ?? MondaySlotStartUtc,
            FullName: "Omar Tariq",
            PhoneCountryCode: "+20",
            PhoneNational: phoneNational,
            Email: email,
            PreferredLocale: locale);

        var resp = await client.PostAsJsonAsync("/api/public/bookings", req, BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var dto = await resp.Content.ReadFromJsonAsync<CreatePublicBookingResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(dto);
        return dto;
    }

    private static byte[] NormalizeTraceIdOnly(byte[] rawUtf8Json)
    {
        var text = Encoding.UTF8.GetString(rawUtf8Json);
        var normalized = TraceIdJsonRegex().Replace(text, "$1__NORMALIZED_TRACE_ID__$2");
        return Encoding.UTF8.GetBytes(normalized);
    }

    [Fact]
    public async Task Lookup_ValidCodeAndLast4_ReturnsSummaryWithMaskedPhoneAndCancelDeadline()
    {
        await using var factory = CreateFactory();
        using var client = BookingTestData.CreateClient(factory);
        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services, durationMinutes: 30, price: 420m);

        var created = await CreateBookingAsync(
            client,
            schedule.Service.Id,
            schedule.Provider.Id,
            MondaySlotStartUtc,
            phoneNational: "01001234567");

        var lookupResp = await client.PostAsJsonAsync(
            "/api/public/bookings/lookup",
            new LookupPublicBookingRequest(created.ReferenceCode, "4567"),
            BookingTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, lookupResp.StatusCode);
        var summary = await lookupResp.Content.ReadFromJsonAsync<PublicBookingLookupResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(summary);

        Assert.Equal(created.ReferenceCode, summary.ReferenceCode);
        Assert.Equal(AppointmentStatus.Pending, summary.Status);
        Assert.Equal(MondaySlotStartUtc, summary.StartUtc);
        Assert.Equal(MondaySlotStartUtc.AddMinutes(30), summary.EndUtc);
        Assert.Equal(schedule.Service.NameAr, summary.ServiceNameAr);
        Assert.Equal(schedule.Service.NameEn, summary.ServiceNameEn);
        Assert.Equal(schedule.Provider.NameAr, summary.ProviderNameAr);
        Assert.Equal(schedule.Provider.NameEn, summary.ProviderNameEn);
        Assert.Equal(420m, summary.Price);
        Assert.Equal("EGP", summary.Currency);
        Assert.Equal("Africa/Cairo", summary.TimeZoneId);
        Assert.Equal("***4567", summary.MaskedPhone);
        Assert.True(summary.CanCancel);
        Assert.Equal(MondaySlotStartUtc.AddHours(-12), summary.CancelDeadlineUtc);
    }

    [Fact]
    public async Task Lookup_AndCancel_UnknownCodeVsWrongLast4_ReturnByteIdentical404Bodies()
    {
        var refGen = new SequenceReferenceCodeGenerator("MWF-2026-5001");
        await using var factory = CreateFactory(refGen: refGen);
        using var client = BookingTestData.CreateClient(factory);
        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);

        // Probe the same /{ref}/cancel path before and after creation so ProblemDetails.instance matches.
        var unknownCancelResp = await client.PostAsJsonAsync(
            "/api/public/bookings/MWF-2026-5001/cancel",
            new CancelPublicBookingRequest("0000", null),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, unknownCancelResp.StatusCode);
        var unknownCancelBytes = await unknownCancelResp.Content.ReadAsByteArrayAsync();

        // Reset lockout counter before creating MWF-2026-5001
        factory.Services.GetRequiredService<IManageLookupLockoutStore>().Clear();

        var created = await CreateBookingAsync(
            client,
            schedule.Service.Id,
            schedule.Provider.Id,
            phoneNational: "01001234567");
        Assert.Equal("MWF-2026-5001", created.ReferenceCode);

        // /lookup: unknown code vs wrong last-4
        var unknownLookupResp = await client.PostAsJsonAsync(
            "/api/public/bookings/lookup",
            new LookupPublicBookingRequest("MWF-2026-9999", "4567"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, unknownLookupResp.StatusCode);
        var unknownLookupBytes = await unknownLookupResp.Content.ReadAsByteArrayAsync();

        var wrongLast4LookupResp = await client.PostAsJsonAsync(
            "/api/public/bookings/lookup",
            new LookupPublicBookingRequest("MWF-2026-5001", "0000"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, wrongLast4LookupResp.StatusCode);
        var wrongLast4LookupBytes = await wrongLast4LookupResp.Content.ReadAsByteArrayAsync();

        Assert.Equal(
            NormalizeTraceIdOnly(unknownLookupBytes),
            NormalizeTraceIdOnly(wrongLast4LookupBytes));

        // /{ref}/cancel: existing code with wrong last-4 vs unknown code on same /{ref}/cancel path
        var wrongLast4CancelResp = await client.PostAsJsonAsync(
            "/api/public/bookings/MWF-2026-5001/cancel",
            new CancelPublicBookingRequest("0000", null),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, wrongLast4CancelResp.StatusCode);
        var wrongLast4CancelBytes = await wrongLast4CancelResp.Content.ReadAsByteArrayAsync();

        Assert.Equal(
            NormalizeTraceIdOnly(unknownCancelBytes),
            NormalizeTraceIdOnly(wrongLast4CancelBytes));
    }

    [Fact]
    public async Task Lookup_FiveFailuresLockOutCodeAcrossLookupAndCancel_With429RetryAfter_AndClearResets()
    {
        var clock = new AdjustableTimeProvider(FixedUtcNow);
        await using var factory = CreateFactory(time: clock);
        using var client = BookingTestData.CreateClient(factory);
        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);

        var created = await CreateBookingAsync(
            client,
            schedule.Service.Id,
            schedule.Provider.Id,
            phoneNational: "01001234567");

        // 5 wrong last-4 attempts across /lookup (3) and /{ref}/cancel (2)
        for (var i = 0; i < 3; i++)
        {
            var resp = await client.PostAsJsonAsync(
                "/api/public/bookings/lookup",
                new LookupPublicBookingRequest(created.ReferenceCode, "0000"),
                BookingTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        for (var i = 0; i < 2; i++)
        {
            var resp = await client.PostAsJsonAsync(
                $"/api/public/bookings/{created.ReferenceCode}/cancel",
                new CancelPublicBookingRequest("0000", null),
                BookingTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        // 6th attempt with VALID last-4 on /lookup -> 429 rate-limited + Retry-After > 0
        var lockedLookup = await client.PostAsJsonAsync(
            "/api/public/bookings/lookup",
            new LookupPublicBookingRequest(created.ReferenceCode, "4567"),
            BookingTestData.JsonOptions);
        await AssertLockedOut429Async(lockedLookup);

        // Attempt with VALID last-4 on /{ref}/cancel -> also locked out (429 rate-limited + Retry-After > 0)
        var lockedCancel = await client.PostAsJsonAsync(
            $"/api/public/bookings/{created.ReferenceCode}/cancel",
            new CancelPublicBookingRequest("4567", null),
            BookingTestData.JsonOptions);
        await AssertLockedOut429Async(lockedCancel);

        // Clear lifts lockout immediately
        factory.Services.GetRequiredService<IManageLookupLockoutStore>().Clear();

        var afterClearLookup = await client.PostAsJsonAsync(
            "/api/public/bookings/lookup",
            new LookupPublicBookingRequest(created.ReferenceCode, "4567"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, afterClearLookup.StatusCode);

        // Lock out again via 5 wrong last-4 attempts, then advance fake clock past 30 min
        for (var i = 0; i < 5; i++)
        {
            var resp = await client.PostAsJsonAsync(
                "/api/public/bookings/lookup",
                new LookupPublicBookingRequest(created.ReferenceCode, "9999"),
                BookingTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        }

        var lockedAgain = await client.PostAsJsonAsync(
            "/api/public/bookings/lookup",
            new LookupPublicBookingRequest(created.ReferenceCode, "4567"),
            BookingTestData.JsonOptions);
        await AssertLockedOut429Async(lockedAgain);

        clock.Advance(TimeSpan.FromMinutes(30).Add(TimeSpan.FromSeconds(1)));

        var afterExpiryLookup = await client.PostAsJsonAsync(
            "/api/public/bookings/lookup",
            new LookupPublicBookingRequest(created.ReferenceCode, "4567"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, afterExpiryLookup.StatusCode);

        var afterExpiryCancel = await client.PostAsJsonAsync(
            $"/api/public/bookings/{created.ReferenceCode}/cancel",
            new CancelPublicBookingRequest("4567", "Unlocked after expiry"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, afterExpiryCancel.StatusCode);
    }

    [Fact]
    public async Task Cancel_BeforeCutoff_CancelsPersistsOutboxAndImmediatelyFreesSlot()
    {
        var clock = new AdjustableTimeProvider(FixedUtcNow);
        var emailGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var emailSender = new StubEmailSender
        {
            CustomHandler = async (_, ct) =>
            {
                await emailGate.Task.WaitAsync(ct);
                return new EmailSendResult(Succeeded: true, ProviderMessageId: "stub-cancel");
            }
        };

        await using var factory = CreateFactory(time: clock, emailSender: emailSender);
        using var client = BookingTestData.CreateClient(factory);
        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);

        var created = await CreateBookingAsync(
            client,
            schedule.Service.Id,
            schedule.Provider.Id,
            MondaySlotStartUtc,
            phoneNational: "01001234567",
            email: "cancel-me@example.com",
            locale: "en");

        // Advance to T-13h (cutoff is 12h)
        var cancelUtc = MondaySlotStartUtc.AddHours(-13);
        clock.SetUtcNow(new DateTimeOffset(cancelUtc, TimeSpan.Zero));

        var cancelResp = await client.PostAsJsonAsync(
            $"/api/public/bookings/{created.ReferenceCode}/cancel",
            new CancelPublicBookingRequest("4567", "Schedule conflict"),
            BookingTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        var cancelledDto = await cancelResp.Content.ReadFromJsonAsync<CancelPublicBookingResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(cancelledDto);
        Assert.Equal(created.ReferenceCode, cancelledDto.ReferenceCode);
        Assert.Equal(AppointmentStatus.Cancelled, cancelledDto.Status);
        Assert.Equal(cancelUtc, cancelledDto.CancelledAtUtc);

        await using (var db = fixture.CreateDbContext())
        {
            var appt = await db.Appointments.AsNoTracking()
                .SingleAsync(a => a.ReferenceCode == created.ReferenceCode);
            Assert.Equal(AppointmentStatus.Cancelled, appt.Status);
            Assert.Equal(cancelUtc, appt.CancelledAtUtc);
            Assert.Equal("Schedule conflict", appt.CancellationReason);

            var cancelledLogs = await db.NotificationLogs.AsNoTracking()
                .Where(n => n.AppointmentId == appt.Id && n.TemplateKey == NotificationTemplateKey.BookingCancelled)
                .ToListAsync();
            Assert.Equal(2, cancelledLogs.Count);

            var emailLog = Assert.Single(cancelledLogs, l => l.Channel == NotificationChannel.Email);
            Assert.Equal(NotificationStatus.Pending, emailLog.Status);
            Assert.Equal("cancel-me@example.com", emailLog.Recipient);
            Assert.False(string.IsNullOrWhiteSpace(emailLog.Subject));
            Assert.Contains("Schedule conflict", emailLog.Body, StringComparison.Ordinal);

            var whatsAppLog = Assert.Single(cancelledLogs, l => l.Channel == NotificationChannel.WhatsAppLink);
            Assert.Equal(NotificationStatus.Generated, whatsAppLog.Status);
            Assert.StartsWith("https://wa.me/201001234567?text=", whatsAppLog.Body, StringComparison.Ordinal);
        }

        // Immediately re-booking the exact same provider & slot succeeds (EX_Appointments_Provider_NoOverlap excludes Cancelled)
        var rebooked = await CreateBookingAsync(
            client,
            schedule.Service.Id,
            schedule.Provider.Id,
            MondaySlotStartUtc,
            phoneNational: "01007778899",
            email: "rebook@example.com");
        Assert.NotEqual(created.ReferenceCode, rebooked.ReferenceCode);

        emailGate.TrySetResult();
    }

    [Fact]
    public async Task Cancel_AfterCutoffReturns422_AndAlreadyCancelledReturns409()
    {
        var clock = new AdjustableTimeProvider(FixedUtcNow);
        await using var factory = CreateFactory(time: clock);
        using var client = BookingTestData.CreateClient(factory);
        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);

        var created = await CreateBookingAsync(
            client,
            schedule.Service.Id,
            schedule.Provider.Id,
            MondaySlotStartUtc,
            phoneNational: "01001234567");

        // T-11h (inside 12h cutoff) -> 422 cancellation-cutoff-passed
        clock.SetUtcNow(new DateTimeOffset(MondaySlotStartUtc.AddHours(-11), TimeSpan.Zero));

        var afterCutoffResp = await client.PostAsJsonAsync(
            $"/api/public/bookings/{created.ReferenceCode}/cancel",
            new CancelPublicBookingRequest("4567", null),
            BookingTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, afterCutoffResp.StatusCode);
        Assert.Equal("application/problem+json", afterCutoffResp.Content.Headers.ContentType?.MediaType);
        using (var doc = JsonDocument.Parse(await afterCutoffResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("cancellation-cutoff-passed", doc.RootElement.GetProperty("code").GetString());
            Assert.Equal("urn:mawidflow:problem:cancellation-cutoff-passed", doc.RootElement.GetProperty("type").GetString());
        }

        // Cancel cleanly at T-13h, then attempt a second cancellation -> 409 invalid-transition
        clock.SetUtcNow(new DateTimeOffset(MondaySlotStartUtc.AddHours(-13), TimeSpan.Zero));

        var firstCancel = await client.PostAsJsonAsync(
            $"/api/public/bookings/{created.ReferenceCode}/cancel",
            new CancelPublicBookingRequest("4567", null),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, firstCancel.StatusCode);

        var secondCancel = await client.PostAsJsonAsync(
            $"/api/public/bookings/{created.ReferenceCode}/cancel",
            new CancelPublicBookingRequest("4567", null),
            BookingTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, secondCancel.StatusCode);
        Assert.Equal("application/problem+json", secondCancel.Content.Headers.ContentType?.MediaType);
        using (var doc = JsonDocument.Parse(await secondCancel.Content.ReadAsStringAsync()))
        {
            Assert.Equal("invalid-transition", doc.RootElement.GetProperty("code").GetString());
            Assert.Equal("urn:mawidflow:problem:invalid-transition", doc.RootElement.GetProperty("type").GetString());
        }
    }

    private static async Task AssertLockedOut429Async(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        Assert.True(response.Headers.TryGetValues("Retry-After", out var retryAfterValues));
        var retryAfterRaw = Assert.Single(retryAfterValues);
        Assert.True(int.TryParse(retryAfterRaw, out var retryAfterSeconds) && retryAfterSeconds > 0);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("rate-limited", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal("urn:mawidflow:problem:rate-limited", doc.RootElement.GetProperty("type").GetString());
    }
}
