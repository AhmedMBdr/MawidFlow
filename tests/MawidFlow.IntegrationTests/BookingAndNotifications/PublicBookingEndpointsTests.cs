using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MawidFlow.IntegrationTests.BookingAndNotifications;

[Trait("Category", "BookingAndNotifications")]
public sealed class PublicBookingEndpointsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    // 2026-12-20 is Sunday (Africa/Cairo UTC+2 winter); 2026-12-21 is Monday.
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTime MondaySlotStartUtc = new(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc);

    public Task InitializeAsync() => BookingTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    private MawidFlowWebApplicationFactory CreateFactory(
        AdjustableTimeProvider? time = null,
        StubEmailSender? emailSender = null,
        IReferenceCodeGenerator? refGen = null,
        PreCommitFailTransactionInterceptor? preCommitInterceptor = null)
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

                if (preCommitInterceptor is not null)
                {
                    services.AddSingleton(preCommitInterceptor);
                    services.AddDbContext<AppDbContext>((_, options) =>
                        options.AddInterceptors(preCommitInterceptor));
                }
            });
    }

    private static CreatePublicBookingRequest ValidRequest(
        Guid serviceId,
        Guid providerId,
        DateTime? startUtc = null,
        string fullName = "Ahmed Hassan",
        string phoneNational = "01001234567",
        string? email = "patient@example.com",
        string locale = "ar") =>
        new(
            ServiceId: serviceId,
            ProviderId: providerId,
            StartUtc: startUtc ?? MondaySlotStartUtc,
            FullName: fullName,
            PhoneCountryCode: "+20",
            PhoneNational: phoneNational,
            Email: email,
            PreferredLocale: locale);

    [Fact]
    public async Task CreatePublicBooking_ValidRequest_Returns201WithLocation_IgnoresTamperedPrice_AndPersistsOutboxRows()
    {
        var emailGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var emailSender = new StubEmailSender
        {
            CustomHandler = async (_, ct) =>
            {
                await emailGate.Task.WaitAsync(ct);
                return new EmailSendResult(Succeeded: true, ProviderMessageId: "stub-1");
            }
        };

        await using var factory = CreateFactory(emailSender: emailSender);
        using var client = BookingTestData.CreateClient(factory);

        var schedule = await BookingTestData.SeedScheduleAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10,
            price: 350m);

        // Send raw JSON containing tampered price, endUtc, and status fields.
        var tamperedJson = JsonSerializer.Serialize(new
        {
            serviceId = schedule.Service.Id,
            providerId = schedule.Provider.Id,
            startUtc = MondaySlotStartUtc,
            fullName = "Sara Mahmoud",
            phoneCountryCode = "+20",
            phoneNational = "01001234567",
            email = "patient@example.com",
            preferredLocale = "ar",
            price = 0,
            endUtc = MondaySlotStartUtc.AddMinutes(1),
            status = "Confirmed"
        }, BookingTestData.JsonOptions);

        using var content = new StringContent(tamperedJson, Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/public/bookings", content);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<CreatePublicBookingResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(created);
        Assert.True(ReferenceCodeGenerator.IsValid(created.ReferenceCode));
        Assert.Equal($"/manage/{created.ReferenceCode}", response.Headers.Location?.ToString());
        Assert.Equal(AppointmentStatus.Pending, created.Status);
        Assert.Equal(350m, created.Price);
        Assert.Equal(MondaySlotStartUtc, created.StartUtc);
        Assert.Equal(MondaySlotStartUtc.AddMinutes(30), created.EndUtc);
        Assert.Equal("EGP", created.Currency);
        Assert.Equal("Africa/Cairo", created.TimeZoneId);

        Assert.StartsWith("https://wa.me/201000000000?text=", created.WhatsAppUrl, StringComparison.Ordinal);
        var decodedClinicWhatsApp = Uri.UnescapeDataString(created.WhatsAppUrl.Split("?text=")[1]);
        Assert.Contains(created.ReferenceCode, decodedClinicWhatsApp, StringComparison.Ordinal);

        // Ensure background dispatcher reached StubEmailSender while transactionally committed Pending state stays intact.
        await emailSender.WaitForStartedCallsAsync(1);

        await using var db = fixture.CreateDbContext();
        var appointment = await db.Appointments.AsNoTracking()
            .SingleOrDefaultAsync(a => a.ReferenceCode == created.ReferenceCode);
        Assert.NotNull(appointment);
        Assert.Equal(AppointmentStatus.Pending, appointment.Status);
        Assert.Equal(350m, appointment.PriceSnapshot);
        Assert.Equal(MondaySlotStartUtc.AddMinutes(30), appointment.EndUtc);
        Assert.Equal(MondaySlotStartUtc.AddMinutes(40), appointment.BufferEndUtc);

        var logs = await db.NotificationLogs.AsNoTracking()
            .Where(n => n.AppointmentId == appointment.Id)
            .ToListAsync();
        Assert.Equal(2, logs.Count);

        var emailLog = Assert.Single(logs, l => l.Channel == NotificationChannel.Email);
        Assert.Equal(NotificationTemplateKey.BookingCreated, emailLog.TemplateKey);
        Assert.Equal(NotificationStatus.Pending, emailLog.Status);
        Assert.Equal(0, emailLog.AttemptCount);
        Assert.Equal("ar", emailLog.Locale);
        Assert.Equal("patient@example.com", emailLog.Recipient);
        Assert.False(string.IsNullOrWhiteSpace(emailLog.Subject));
        Assert.Contains("dir=\"rtl\"", emailLog.Body, StringComparison.Ordinal);
        Assert.Contains(created.ReferenceCode, emailLog.Body, StringComparison.Ordinal);

        var whatsAppLog = Assert.Single(logs, l => l.Channel == NotificationChannel.WhatsAppLink);
        Assert.Equal(NotificationTemplateKey.BookingCreated, whatsAppLog.TemplateKey);
        Assert.Equal(NotificationStatus.Generated, whatsAppLog.Status);
        Assert.Equal("ar", whatsAppLog.Locale);
        Assert.Equal("+201001234567", whatsAppLog.Recipient);
        Assert.Null(whatsAppLog.Subject);
        Assert.StartsWith("https://wa.me/201001234567?text=", whatsAppLog.Body, StringComparison.Ordinal);

        emailGate.TrySetResult();
    }

    [Fact]
    public async Task CreatePublicBooking_SameIdempotencyKeyWithin10Min_ReturnsIdentical201WithSingleRow_AndClearEvicts()
    {
        var clock = new AdjustableTimeProvider(FixedUtcNow);
        await using var factory = CreateFactory(time: clock);
        using var client = BookingTestData.CreateClient(factory);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var payload = ValidRequest(schedule.Service.Id, schedule.Provider.Id);

        using var req1 = new HttpRequestMessage(HttpMethod.Post, "/api/public/bookings")
        {
            Content = JsonContent.Create(payload, options: BookingTestData.JsonOptions)
        };
        req1.Headers.Add("Idempotency-Key", "idem-key-1");

        var resp1 = await client.SendAsync(req1);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
        var raw1 = await resp1.Content.ReadAsStringAsync();

        clock.Advance(TimeSpan.FromMinutes(5));

        using var req2 = new HttpRequestMessage(HttpMethod.Post, "/api/public/bookings")
        {
            Content = JsonContent.Create(payload, options: BookingTestData.JsonOptions)
        };
        req2.Headers.Add("Idempotency-Key", "idem-key-1");

        var resp2 = await client.SendAsync(req2);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);
        var raw2 = await resp2.Content.ReadAsStringAsync();
        Assert.Equal(raw1, raw2);

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(1, await db.Appointments.CountAsync());
            Assert.Equal(1, await db.Customers.CountAsync());
        }

        var firstDto = JsonSerializer.Deserialize<CreatePublicBookingResponse>(raw1, BookingTestData.JsonOptions)!;

        // Clear idempotency store and verify a new request with the same key executes fresh.
        factory.Services.GetRequiredService<IBookingIdempotencyStore>().Clear();

        var freshPayload = payload with { StartUtc = MondaySlotStartUtc.AddHours(1) };
        using var req3 = new HttpRequestMessage(HttpMethod.Post, "/api/public/bookings")
        {
            Content = JsonContent.Create(freshPayload, options: BookingTestData.JsonOptions)
        };
        req3.Headers.Add("Idempotency-Key", "idem-key-1");

        var resp3 = await client.SendAsync(req3);
        Assert.Equal(HttpStatusCode.Created, resp3.StatusCode);
        var thirdDto = await resp3.Content.ReadFromJsonAsync<CreatePublicBookingResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(thirdDto);
        Assert.NotEqual(firstDto.ReferenceCode, thirdDto.ReferenceCode);

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(2, await db.Appointments.CountAsync());
        }
    }

    [Fact]
    public async Task CreatePublicBooking_ExistingCustomerPhone_PreservesFullName_FillsNullEmailOnly_AndUpdatesLocale()
    {
        await using var factory = CreateFactory();
        using var client = BookingTestData.CreateClient(factory);
        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);

        // 1. First booking: Email is null, locale is "ar"
        var resp1 = await client.PostAsJsonAsync(
            "/api/public/bookings",
            ValidRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                MondaySlotStartUtc,
                fullName: "Fatima Ali",
                phoneNational: "01001112233",
                email: null,
                locale: "ar"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);

        // 2. Second booking: same phone (without leading zero), different FullName, non-null Email, locale "en"
        var resp2 = await client.PostAsJsonAsync(
            "/api/public/bookings",
            ValidRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                MondaySlotStartUtc.AddHours(1),
                fullName: "Different Name",
                phoneNational: "1001112233",
                email: "fatima@example.com",
                locale: "en"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);

        await using (var db = fixture.CreateDbContext())
        {
            var customer = await db.Customers.AsNoTracking().SingleAsync();
            Assert.Equal("Fatima Ali", customer.FullName);
            Assert.Equal("fatima@example.com", customer.Email);
            Assert.Equal("en", customer.PreferredLocale);
        }

        // 3. Third booking: attempts to overwrite non-null Email and FullName, updates locale back to "ar"
        var resp3 = await client.PostAsJsonAsync(
            "/api/public/bookings",
            ValidRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                MondaySlotStartUtc.AddHours(2),
                fullName: "Third Attempt Name",
                phoneNational: "01001112233",
                email: "overwrite@example.com",
                locale: "ar"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, resp3.StatusCode);

        await using (var db = fixture.CreateDbContext())
        {
            var customer = await db.Customers.AsNoTracking().SingleAsync();
            Assert.Equal("Fatima Ali", customer.FullName);
            Assert.Equal("fatima@example.com", customer.Email);
            Assert.Equal("ar", customer.PreferredLocale);
            Assert.Equal(3, await db.Appointments.CountAsync());
        }
    }

    [Fact]
    public async Task CreatePublicBooking_ReferenceCodeCollision23505_RetriesAndSucceeds_AndExhaustionReturns500()
    {
        var refGen = new SequenceReferenceCodeGenerator();
        await using var factory = CreateFactory(refGen: refGen);
        using var client = BookingTestData.CreateClient(factory);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var existingCustomer = await CatalogTestData.SeedCustomerAsync(factory.Services, phoneNormalized: "+201009000001");
        await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            schedule.Provider.Id,
            schedule.Service.Id,
            existingCustomer.Id,
            MondaySlotStartUtc.AddHours(-1),
            referenceCode: "MWF-2026-9001");

        // Collide once on MWF-2026-9001, then succeed on MWF-2026-9002.
        refGen.Enqueue("MWF-2026-9001", "MWF-2026-9002");

        var retryResp = await client.PostAsJsonAsync(
            "/api/public/bookings",
            ValidRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                MondaySlotStartUtc.AddHours(1),
                phoneNational: "01002223344",
                email: "retry@example.com"),
            BookingTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, retryResp.StatusCode);
        var retryDto = await retryResp.Content.ReadFromJsonAsync<CreatePublicBookingResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(retryDto);
        Assert.Equal("MWF-2026-9002", retryDto.ReferenceCode);

        // Exhaust all 5 retry attempts with consecutive collisions.
        refGen.Enqueue("MWF-2026-9001", "MWF-2026-9001", "MWF-2026-9001", "MWF-2026-9001", "MWF-2026-9001");

        var exhaustedResp = await client.PostAsJsonAsync(
            "/api/public/bookings",
            ValidRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                MondaySlotStartUtc.AddHours(2),
                phoneNational: "01003334455",
                email: "exhaust@example.com"),
            BookingTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.InternalServerError, exhaustedResp.StatusCode);
        Assert.Equal("application/problem+json", exhaustedResp.Content.Headers.ContentType?.MediaType);
        using (var doc = JsonDocument.Parse(await exhaustedResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("internal-error", doc.RootElement.GetProperty("code").GetString());
            Assert.Equal("urn:mawidflow:problem:internal-error", doc.RootElement.GetProperty("type").GetString());
        }

        await using var db = fixture.CreateDbContext();
        Assert.False(await db.Customers.AnyAsync(c => c.PhoneNormalized == "+201003334455"));
        Assert.Equal(2, await db.Appointments.CountAsync());
        Assert.Equal(2, await db.NotificationLogs.CountAsync());
        Assert.False(await db.NotificationLogs.AnyAsync(n => n.Recipient == "+201003334455" || n.Recipient == "exhaust@example.com"));
    }

    [Fact]
    public async Task CreatePublicBooking_OverlappingSlot23P01_RollsBackZeroOrphanRows_AndReturnsOrderedAlternatives()
    {
        await using var factory = CreateFactory();
        using var client = BookingTestData.CreateClient(factory);

        // Duration 30m + Buffer 10m; Monday working hours in Africa/Cairo (UTC+2 winter):
        // Provider A: 11:15-13:30 Cairo (09:15-11:30 UTC). Occupied slot: 10:00-10:40 UTC.
        // Free slots on Provider A: 09:15 UTC (dist 45m), 10:45 UTC (dist 45m), 11:00 UTC (dist 60m).
        var scheduleA = await BookingTestData.SeedScheduleAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10,
            price: 300m,
            providerNameEn: "Dr. A",
            providerDisplayOrder: 1,
            shifts: [(DayOfWeek.Monday, new TimeOnly(11, 15), new TimeOnly(13, 30))]);

        var serviceId = scheduleA.Service.Id;
        var providerB = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. B", displayOrder: 2, serviceIds: [serviceId]);
        var providerC = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. C", displayOrder: 3, serviceIds: [serviceId]);
        var providerE = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. E", displayOrder: 4, serviceIds: [serviceId]);
        var unlinkedProvider = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Unlinked", displayOrder: 0);
        var inactiveLinkedProvider = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Inactive", isActive: false, displayOrder: 0, serviceIds: [serviceId]);

        foreach (var otherId in new[] { providerB.Id, providerC.Id, providerE.Id, unlinkedProvider.Id, inactiveLinkedProvider.Id })
        {
            await BookingTestData.SeedWorkingHoursAsync(
                factory.Services,
                otherId,
                (DayOfWeek.Monday, new TimeOnly(11, 30), new TimeOnly(13, 0)));
        }

        var conflictStartUtc = new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc);
        var existingCustomer = await CatalogTestData.SeedCustomerAsync(factory.Services, phoneNormalized: "+201009990001");
        await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            scheduleA.Provider.Id,
            serviceId,
            existingCustomer.Id,
            conflictStartUtc,
            durationMinutes: 30,
            bufferMinutes: 10,
            status: AppointmentStatus.Confirmed,
            referenceCode: "MWF-2026-8100");

        var conflictResp = await client.PostAsJsonAsync(
            "/api/public/bookings",
            ValidRequest(
                serviceId,
                scheduleA.Provider.Id,
                conflictStartUtc,
                fullName: "Losing Customer",
                phoneNational: "01005556677",
                email: "loser@example.com"),
            BookingTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);
        Assert.Equal("application/problem+json", conflictResp.Content.Headers.ContentType?.MediaType);

        using (var doc = JsonDocument.Parse(await conflictResp.Content.ReadAsStringAsync()))
        {
            var root = doc.RootElement;
            Assert.Equal("slot-conflict", root.GetProperty("code").GetString());
            Assert.Equal("urn:mawidflow:problem:slot-conflict", root.GetProperty("type").GetString());

            var alternatives = root.GetProperty("alternatives").EnumerateArray().ToArray();
            Assert.Equal(5, alternatives.Length);

            // 1-3: same provider same day ordered by distance (45m tie broken earlier: 09:15 before 10:45, then 11:00 at 60m)
            Assert.Equal(scheduleA.Provider.Id, alternatives[0].GetProperty("providerId").GetGuid());
            Assert.Equal(new DateTime(2026, 12, 21, 9, 15, 0, DateTimeKind.Utc), alternatives[0].GetProperty("startUtc").GetDateTime().ToUniversalTime());

            Assert.Equal(scheduleA.Provider.Id, alternatives[1].GetProperty("providerId").GetGuid());
            Assert.Equal(new DateTime(2026, 12, 21, 10, 45, 0, DateTimeKind.Utc), alternatives[1].GetProperty("startUtc").GetDateTime().ToUniversalTime());

            Assert.Equal(scheduleA.Provider.Id, alternatives[2].GetProperty("providerId").GetGuid());
            Assert.Equal(new DateTime(2026, 12, 21, 11, 0, 0, DateTimeKind.Utc), alternatives[2].GetProperty("startUtc").GetDateTime().ToUniversalTime());

            // 4-5: other active linked providers free at exact requested start (capped at 5 total, Provider E omitted)
            Assert.Equal(providerB.Id, alternatives[3].GetProperty("providerId").GetGuid());
            Assert.Equal(conflictStartUtc, alternatives[3].GetProperty("startUtc").GetDateTime().ToUniversalTime());

            Assert.Equal(providerC.Id, alternatives[4].GetProperty("providerId").GetGuid());
            Assert.Equal(conflictStartUtc, alternatives[4].GetProperty("startUtc").GetDateTime().ToUniversalTime());
        }

        // Verify 23P01 transaction rolled back cleanly with zero orphan rows for the losing request.
        await using var db = fixture.CreateDbContext();
        Assert.False(await db.Customers.AnyAsync(c => c.PhoneNormalized == "+201005556677"));
        Assert.Equal(1, await db.Customers.CountAsync());
        Assert.Equal(1, await db.Appointments.CountAsync());
        Assert.Equal(0, await db.NotificationLogs.CountAsync());
    }

    [Fact]
    public async Task CreatePublicBooking_PreCommitFailure_RollsBackAtomicallyWithZeroOrphanRows()
    {
        var interceptor = new PreCommitFailTransactionInterceptor();
        await using var factory = CreateFactory(preCommitInterceptor: interceptor);
        using var client = BookingTestData.CreateClient(factory);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);

        interceptor.Arm();
        var response = await client.PostAsJsonAsync(
            "/api/public/bookings",
            ValidRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                MondaySlotStartUtc,
                fullName: "PreCommit Rollback",
                phoneNational: "01006667788",
                email: "precommit@example.com"),
            BookingTestData.JsonOptions);
        interceptor.Disarm();

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using (var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync()))
        {
            Assert.Equal("internal-error", doc.RootElement.GetProperty("code").GetString());
            Assert.Equal("urn:mawidflow:problem:internal-error", doc.RootElement.GetProperty("type").GetString());
        }

        Assert.Equal(1, interceptor.FailureCount);

        await using var db = fixture.CreateDbContext();
        Assert.Equal(0, await db.Customers.CountAsync());
        Assert.Equal(0, await db.Appointments.CountAsync());
        Assert.Equal(0, await db.NotificationLogs.CountAsync());
    }

    [Fact]
    public async Task CreatePublicBooking_InvalidSlotOrMismatch_Returns422()
    {
        await using var factory = CreateFactory();
        using var client = BookingTestData.CreateClient(factory);

        var schedule = await BookingTestData.SeedScheduleAsync(
            factory.Services,
            shifts:
            [
                (DayOfWeek.Sunday, new TimeOnly(9, 0), new TimeOnly(17, 0)),
                (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0))
            ]);

        await BookingTestData.SeedBlockedSlotAsync(
            factory.Services,
            schedule.Provider.Id,
            MondaySlotStartUtc.AddHours(2),
            MondaySlotStartUtc.AddHours(3));

        // 1. Blocked slot -> 422 slot-unavailable
        await Assert422CodeAsync(
            client,
            ValidRequest(schedule.Service.Id, schedule.Provider.Id, MondaySlotStartUtc.AddHours(2)),
            "slot-unavailable");

        // 2. Outside working hours (06:00 UTC = 08:00 Cairo < 09:00) -> 422 slot-unavailable
        await Assert422CodeAsync(
            client,
            ValidRequest(schedule.Service.Id, schedule.Provider.Id, new DateTime(2026, 12, 21, 6, 0, 0, DateTimeKind.Utc)),
            "slot-unavailable");

        // 3. Inside lead time (FixedUtcNow 08:00 UTC + 30m < 60m PublicMinLeadMinutes) -> 422 slot-unavailable
        await Assert422CodeAsync(
            client,
            ValidRequest(schedule.Service.Id, schedule.Provider.Id, FixedUtcNow.UtcDateTime.AddMinutes(30)),
            "slot-unavailable");

        // 4. Unspecified timestamp kind -> 422 slot-unavailable
        var unspecifiedJson = JsonSerializer.Serialize(new
        {
            serviceId = schedule.Service.Id,
            providerId = schedule.Provider.Id,
            startUtc = "2026-12-21T08:00:00",
            fullName = "Ahmed Hassan",
            phoneCountryCode = "+20",
            phoneNational = "01001234567",
            email = "patient@example.com",
            preferredLocale = "ar"
        }, BookingTestData.JsonOptions);
        using var unspecifiedContent = new StringContent(unspecifiedJson, Encoding.UTF8, "application/json");
        var unspecifiedResp = await client.PostAsync("/api/public/bookings", unspecifiedContent);
        await Assert422ResponseAsync(unspecifiedResp, "slot-unavailable");

        // 5. Inactive service -> 422 provider-service-mismatch
        var inactiveService = await CatalogTestData.SeedServiceAsync(factory.Services, isActive: false);
        var providerForInactiveService = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [inactiveService.Id]);
        await Assert422CodeAsync(
            client,
            ValidRequest(inactiveService.Id, providerForInactiveService.Id, MondaySlotStartUtc),
            "provider-service-mismatch");

        // 6. Inactive provider -> 422 provider-service-mismatch
        var inactiveProvider = await CatalogTestData.SeedProviderAsync(factory.Services, isActive: false, serviceIds: [schedule.Service.Id]);
        await Assert422CodeAsync(
            client,
            ValidRequest(schedule.Service.Id, inactiveProvider.Id, MondaySlotStartUtc),
            "provider-service-mismatch");

        // 7. Unlinked active service & active provider -> 422 provider-service-mismatch
        var unlinkedProvider = await CatalogTestData.SeedProviderAsync(factory.Services);
        await Assert422CodeAsync(
            client,
            ValidRequest(schedule.Service.Id, unlinkedProvider.Id, MondaySlotStartUtc),
            "provider-service-mismatch");
    }

    private static async Task Assert422CodeAsync(
        HttpClient client,
        CreatePublicBookingRequest request,
        string expectedCode)
    {
        var response = await client.PostAsJsonAsync("/api/public/bookings", request, BookingTestData.JsonOptions);
        await Assert422ResponseAsync(response, expectedCode);
    }

    private static async Task Assert422ResponseAsync(HttpResponseMessage response, string expectedCode)
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("code").GetString());
        Assert.Equal($"urn:mawidflow:problem:{expectedCode}", doc.RootElement.GetProperty("type").GetString());
    }
}
