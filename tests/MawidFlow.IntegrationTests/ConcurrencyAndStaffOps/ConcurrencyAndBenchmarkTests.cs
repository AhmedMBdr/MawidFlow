using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.BookingAndNotifications;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace MawidFlow.IntegrationTests.ConcurrencyAndStaffOps;

public sealed class ConcurrencyAndBenchmarkTests(PostgresTestFixture fixture, ITestOutputHelper output)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    private const int ConcurrencyRequestCount = 20;
    private const int WarmupRequestCount = 10;
    private const int BenchmarkRequestCount = 200;

    public Task InitializeAsync() => StaffOpsTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ConcurrentBooking_20RequestsViaTaskWhenAll_ProducesExactlyOne201AndNineteen409SlotConflicts()
    {
        var clock = new AdjustableTimeProvider(
            new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 10, 0), TimeSpan.Zero));
        var emailSender = new StubEmailSender();
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock, emailSender: emailSender);
        using var client = StaffOpsTestData.CreateClient(factory);

        var service = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10,
            price: 350m);
        var targetProvider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameEn: "Dr. Target",
            displayOrder: 1,
            serviceIds: [service.Id]);
        var alternativeProvider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameEn: "Dr. Alternative",
            displayOrder: 2,
            serviceIds: [service.Id]);

        await BookingTestData.SeedWorkingHoursAsync(
            factory.Services,
            targetProvider.Id,
            (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));
        await BookingTestData.SeedWorkingHoursAsync(
            factory.Services,
            alternativeProvider.Id,
            (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));

        var targetStartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0);

        var requests = Enumerable.Range(1, ConcurrencyRequestCount)
            .Select(i =>
            {
                var payload = new CreatePublicBookingRequest(
                    ServiceId: service.Id,
                    ProviderId: targetProvider.Id,
                    StartUtc: targetStartUtc,
                    FullName: $"Concurrent Patient {i:D2}",
                    PhoneCountryCode: "+20",
                    PhoneNational: $"0101000{i:D4}",
                    Email: $"concurrent-{i:D2}@example.com",
                    PreferredLocale: i % 2 == 0 ? "en" : "ar");

                var req = new HttpRequestMessage(HttpMethod.Post, "/api/public/bookings")
                {
                    Content = JsonContent.Create(payload, options: StaffOpsTestData.JsonOptions)
                };
                req.Headers.Add("Idempotency-Key", $"concurrent-booking-{i:D2}-{Guid.NewGuid():N}");
                return req;
            })
            .ToArray();

        HttpResponseMessage[] responses = [];
        try
        {
            responses = await Task.WhenAll(requests.Select(req => client.SendAsync(req)));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(ConcurrencyRequestCount - 1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            var winnerResp = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
            var winnerDto = await winnerResp.Content.ReadFromJsonAsync<CreatePublicBookingResponse>(StaffOpsTestData.JsonOptions);
            Assert.NotNull(winnerDto);

            foreach (var conflictResp in responses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
            {
                await AssertSlotConflictProblemAsync(conflictResp);
            }

            // Wait for background notification dispatch on the single winning appointment before inspecting DB & teardown.
            await emailSender.WaitForCallsAsync(1);
            Assert.Equal(1, emailSender.CallCount);

            await using var db = fixture.CreateDbContext();
            var activeAtSlot = await db.Appointments
                .AsNoTracking()
                .Where(a =>
                    a.ProviderId == targetProvider.Id
                    && a.StartUtc == targetStartUtc
                    && a.Status != AppointmentStatus.Cancelled
                    && a.Status != AppointmentStatus.NoShow)
                .ToListAsync();

            var winningAppointment = Assert.Single(activeAtSlot);
            Assert.Equal(winnerDto.ReferenceCode, winningAppointment.ReferenceCode);
            Assert.Equal(1, await db.Appointments.CountAsync());
            Assert.Equal(1, await db.Customers.CountAsync());

            var sentEmailLog = await StaffOpsTestData.WaitForEmailLogAsync(
                fixture,
                l => l.AppointmentId == winningAppointment.Id
                     && l.Channel == NotificationChannel.Email
                     && l.Status == NotificationStatus.Sent);
            Assert.Equal(NotificationTemplateKey.BookingCreated, sentEmailLog.TemplateKey);

            var notificationLogs = await db.NotificationLogs.AsNoTracking().ToListAsync();
            Assert.NotEmpty(notificationLogs);
            Assert.All(notificationLogs, log => Assert.Equal(winningAppointment.Id, log.AppointmentId));
        }
        finally
        {
            foreach (var req in requests)
            {
                req.Dispose();
            }

            foreach (var resp in responses)
            {
                resp.Dispose();
            }
        }
    }

    [Fact]
    [Trait("Category", "Concurrency")]
    public async Task ConcurrentReschedule_20RequestsViaTaskWhenAll_ProducesExactlyOne200AndNineteen409_LeavingLosersUnchanged()
    {
        var clock = new AdjustableTimeProvider(
            new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 10, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var receptionistAuth = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        using var client = receptionistAuth.Client;

        var service = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10,
            price: 300m);
        var targetProvider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameEn: "Dr. Target",
            displayOrder: 1,
            serviceIds: [service.Id]);
        var helperProvider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameEn: "Dr. Helper",
            displayOrder: 2,
            serviceIds: [service.Id]);

        await BookingTestData.SeedWorkingHoursAsync(
            factory.Services,
            targetProvider.Id,
            (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));
        await BookingTestData.SeedWorkingHoursAsync(
            factory.Services,
            helperProvider.Id,
            (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Reschedule Patient");
        var targetStartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0);

        // Seed 20 non-overlapping Confirmed appointments on Tuesday/Wednesday across 10 hourly slots per day.
        var seeded = new List<(Guid Id, Guid OriginalProviderId, DateTime OriginalStartUtc, uint RowVersion)>(ConcurrencyRequestCount);
        for (var i = 0; i < ConcurrencyRequestCount; i++)
        {
            var day = i < 10 ? 22 : 23;
            var hour = 9 + (i % 10);
            var originalStartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, day, hour, 0);
            var appt = await StaffOpsTestData.SeedAppointmentAsync(
                factory.Services,
                helperProvider.Id,
                service.Id,
                customer.Id,
                originalStartUtc,
                durationMinutes: 30,
                bufferMinutes: 10,
                status: AppointmentStatus.Confirmed);

            seeded.Add((appt.Id, appt.ProviderId, originalStartUtc, appt.RowVersion));
        }

        var requests = seeded
            .Select(item => new HttpRequestMessage(HttpMethod.Put, $"/api/admin/appointments/{item.Id}/schedule")
            {
                Content = JsonContent.Create(
                    new RescheduleAppointmentRequest(targetStartUtc, targetProvider.Id, item.RowVersion),
                    options: StaffOpsTestData.JsonOptions)
            })
            .ToArray();

        HttpResponseMessage[] responses = [];
        try
        {
            responses = await Task.WhenAll(requests.Select(req => client.SendAsync(req)));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.Equal(ConcurrencyRequestCount - 1, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

            var winnerIndex = Array.FindIndex(responses, r => r.StatusCode == HttpStatusCode.OK);
            Assert.True(winnerIndex >= 0);

            var winnerDto = await responses[winnerIndex].Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
            Assert.NotNull(winnerDto);
            Assert.Equal(seeded[winnerIndex].Id, winnerDto.Id);
            Assert.Equal(targetProvider.Id, winnerDto.Provider.Id);
            Assert.Equal(targetStartUtc, winnerDto.StartUtc);

            for (var i = 0; i < responses.Length; i++)
            {
                if (i == winnerIndex)
                {
                    continue;
                }

                await AssertSlotConflictProblemAsync(responses[i]);
            }

            await using var db = fixture.CreateDbContext();
            var activeAtTarget = await db.Appointments
                .AsNoTracking()
                .Where(a =>
                    a.ProviderId == targetProvider.Id
                    && a.StartUtc == targetStartUtc
                    && a.Status != AppointmentStatus.Cancelled
                    && a.Status != AppointmentStatus.NoShow)
                .ToListAsync();

            var dbWinner = Assert.Single(activeAtTarget);
            Assert.Equal(seeded[winnerIndex].Id, dbWinner.Id);

            var persistedById = await db.Appointments
                .AsNoTracking()
                .ToDictionaryAsync(a => a.Id);

            for (var i = 0; i < seeded.Count; i++)
            {
                if (i == winnerIndex)
                {
                    continue;
                }

                var original = seeded[i];
                var current = persistedById[original.Id];
                Assert.Equal(original.OriginalProviderId, current.ProviderId);
                Assert.Equal(original.OriginalStartUtc, DateTime.SpecifyKind(current.StartUtc, DateTimeKind.Utc));
                Assert.Equal(original.RowVersion, current.RowVersion);
            }
        }
        finally
        {
            foreach (var req in requests)
            {
                req.Dispose();
            }

            foreach (var resp in responses)
            {
                resp.Dispose();
            }
        }
    }

    [Fact]
    [Trait("Category", "Performance")]
    public async Task WarmP95Latency_200Requests_SlotsUnder300ms_AndDashboardUnder400ms()
    {
        // Sunday 2026-12-20 10:00 Africa/Cairo = 08:00Z.
        var clock = new AdjustableTimeProvider(
            new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 10, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);

        var (slotsService, primaryProvider) = await SeedRealisticClinicDatasetAsync(factory.Services, clock.GetUtcNow().UtcDateTime);

        using var publicClient = StaffOpsTestData.CreateClient(factory);
        var adminAuth = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClient = adminAuth.Client;

        var slotsUrl = $"/api/public/slots?serviceId={slotsService.Id}&providerId={primaryProvider.Id}&date=2026-12-21";
        const string dashboardUrl = "/api/admin/dashboard/today";

        // Warmup (excluded from p50/p95/max measurements)
        for (var i = 0; i < WarmupRequestCount; i++)
        {
            using var warmupSlotsResp = await publicClient.GetAsync(slotsUrl);
            Assert.Equal(HttpStatusCode.OK, warmupSlotsResp.StatusCode);

            using var warmupDashResp = await adminClient.GetAsync(dashboardUrl);
            Assert.Equal(HttpStatusCode.OK, warmupDashResp.StatusCode);
        }

        var slotsLatenciesMs = await MeasureGetLatenciesAsync(publicClient, slotsUrl, BenchmarkRequestCount);
        var dashboardLatenciesMs = await MeasureGetLatenciesAsync(adminClient, dashboardUrl, BenchmarkRequestCount);

        var (slotsP50Ms, slotsP95Ms, slotsMaxMs) = SummarizeLatencies(slotsLatenciesMs);
        var (dashboardP50Ms, dashboardP95Ms, dashboardMaxMs) = SummarizeLatencies(dashboardLatenciesMs);

        output.WriteLine($"GET /api/public/slots (n={BenchmarkRequestCount}): p50={slotsP50Ms:F2} ms, p95={slotsP95Ms:F2} ms, max={slotsMaxMs:F2} ms");
        output.WriteLine($"GET /api/admin/dashboard/today (n={BenchmarkRequestCount}): p50={dashboardP50Ms:F2} ms, p95={dashboardP95Ms:F2} ms, max={dashboardMaxMs:F2} ms");

        Assert.True(slotsP95Ms <= 300.0, $"Expected GET /api/public/slots warm p95 <= 300.0 ms, actual {slotsP95Ms:F2} ms.");
        Assert.True(dashboardP95Ms <= 400.0, $"Expected GET /api/admin/dashboard/today warm p95 <= 400.0 ms, actual {dashboardP95Ms:F2} ms.");
    }

    private static async Task AssertSlotConflictProblemAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)HttpStatusCode.Conflict, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("slot-conflict", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal("urn:mawidflow:problem:slot-conflict", doc.RootElement.GetProperty("type").GetString());
        var alternatives = doc.RootElement.GetProperty("alternatives");
        Assert.Equal(JsonValueKind.Array, alternatives.ValueKind);
        Assert.True(alternatives.GetArrayLength() > 0, "Expected non-empty alternatives in 409 slot-conflict response.");
    }

    private static async Task<List<double>> MeasureGetLatenciesAsync(HttpClient client, string url, int count)
    {
        var samples = new List<double>(count);
        for (var i = 0; i < count; i++)
        {
            var sw = Stopwatch.StartNew();
            using var resp = await client.GetAsync(url);
            sw.Stop();
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            samples.Add(sw.Elapsed.TotalMilliseconds);
        }

        return samples;
    }

    private static (double P50Ms, double P95Ms, double MaxMs) SummarizeLatencies(List<double> samples)
    {
        samples.Sort();
        var p50 = samples[(int)Math.Ceiling(0.50 * samples.Count) - 1];
        var p95 = samples[(int)Math.Ceiling(0.95 * samples.Count) - 1];
        var max = samples[^1];
        return (p50, p95, max);
    }

    private static async Task<(Service SlotsService, Provider PrimaryProvider)> SeedRealisticClinicDatasetAsync(
        IServiceProvider sp,
        DateTime nowUtc)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var services = new[]
        {
            CreateService("كشف سريع", "Quick Consult", 20, 5, 200m, 0, nowUtc),
            CreateService("كشف عام", "General Consultation", 30, 10, 300m, 1, nowUtc),
            CreateService("متابعة", "Follow-Up Visit", 30, 5, 250m, 2, nowUtc),
            CreateService("استشارة متخصصة", "Specialist Assessment", 45, 10, 500m, 3, nowUtc),
            CreateService("فحص شامل", "Comprehensive Review", 30, 10, 400m, 4, nowUtc),
            CreateService("جلسة مطولة", "Extended Session", 60, 15, 650m, 5, nowUtc)
        };
        db.Services.AddRange(services);

        var providers = new[]
        {
            CreateProvider("د. سارة حسن", "Dr. Sara Hassan", 0, nowUtc),
            CreateProvider("د. كريم منصور", "Dr. Karim Mansour", 1, nowUtc),
            CreateProvider("د. ندى فاروق", "Dr. Nada Farouk", 2, nowUtc)
        };
        db.Providers.AddRange(providers);

        foreach (var provider in providers)
        {
            foreach (var service in services)
            {
                db.ProviderServices.Add(new ProviderService
                {
                    ProviderId = provider.Id,
                    ServiceId = service.Id
                });
            }

            // Split morning + evening shifts across all 7 days.
            foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
            {
                db.WorkingHours.Add(new WorkingHour
                {
                    Id = Guid.CreateVersion7(),
                    ProviderId = provider.Id,
                    DayOfWeek = (short)day,
                    StartTime = new TimeOnly(9, 0),
                    EndTime = new TimeOnly(13, 0)
                });
                db.WorkingHours.Add(new WorkingHour
                {
                    Id = Guid.CreateVersion7(),
                    ProviderId = provider.Id,
                    DayOfWeek = (short)day,
                    StartTime = new TimeOnly(16, 0),
                    EndTime = new TimeOnly(20, 0)
                });
            }
        }

        // 1 blocked slot on tomorrow's public slot query day (2026-12-21 12:00-13:00 Cairo).
        db.BlockedTimeSlots.Add(new BlockedTimeSlot
        {
            Id = Guid.CreateVersion7(),
            ProviderId = providers[0].Id,
            StartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 12, 0),
            EndUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 13, 0),
            Reason = "Clinic conference",
            CreatedAtUtc = nowUtc
        });

        var customers = Enumerable.Range(1, 25)
            .Select(i => new Customer
            {
                Id = Guid.CreateVersion7(),
                FullName = $"Clinic Patient {i:D2}",
                PhoneNormalized = $"+20102000{i:D4}",
                Email = i % 2 == 0 ? $"clinic-patient-{i:D2}@example.com" : null,
                PreferredLocale = i % 3 == 0 ? "en" : "ar",
                NoShowCount = i % 7 == 0 ? 1 : 0,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            })
            .ToArray();
        db.Customers.AddRange(customers);

        // Build 60 non-overlapping appointments spanning today -30 to +7 days (today = 2026-12-20 Cairo).
        var todayLocal = new DateOnly(2026, 12, 20);
        var appointments = new List<Appointment>(60);
        var refSeq = 8000;
        var customerIdx = 0;

        void AddAppt(Provider provider, Service service, DateOnly date, int hour, AppointmentStatus status, PaymentStatus payment)
        {
            var customer = customers[customerIdx++ % customers.Length];
            var startUtc = StaffOpsTestData.CairoLocalToUtc(date.Year, date.Month, date.Day, hour, 0);
            var endUtc = startUtc.AddMinutes(service.DurationMinutes);
            var bufferEndUtc = endUtc.AddMinutes(service.BufferMinutes);

            appointments.Add(new Appointment
            {
                Id = Guid.CreateVersion7(),
                ReferenceCode = $"MWF-2026-{refSeq++:D4}",
                CustomerId = customer.Id,
                ProviderId = provider.Id,
                ServiceId = service.Id,
                StartUtc = startUtc,
                EndUtc = endUtc,
                BufferEndUtc = bufferEndUtc,
                Status = status,
                PaymentStatus = payment,
                PriceSnapshot = service.Price,
                CancelledAtUtc = status == AppointmentStatus.Cancelled ? nowUtc : null,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
        }

        // 12 appointments today (4 per provider, spaced by >= 2 hours so max 75m duration+buffer never overlaps).
        int[] todayHours = [9, 11, 16, 18];
        AppointmentStatus[] todayStatuses =
        [
            AppointmentStatus.Completed,
            AppointmentStatus.CheckedIn,
            AppointmentStatus.Confirmed,
            AppointmentStatus.Pending,
            AppointmentStatus.Confirmed,
            AppointmentStatus.NoShow,
            AppointmentStatus.Completed,
            AppointmentStatus.Cancelled,
            AppointmentStatus.Pending,
            AppointmentStatus.Confirmed,
            AppointmentStatus.CheckedIn,
            AppointmentStatus.Completed
        ];
        for (var i = 0; i < 12; i++)
        {
            var provider = providers[i / 4];
            var service = services[i % services.Length];
            var status = todayStatuses[i];
            var payment = status == AppointmentStatus.Completed ? PaymentStatus.PaidAtDesk : PaymentStatus.Unpaid;
            AddAppt(provider, service, todayLocal, todayHours[i % 4], status, payment);
        }

        // 9 appointments tomorrow (2026-12-21, 3 per provider) on the day queried by GET /api/public/slots.
        int[] tomorrowHours = [9, 11, 16];
        for (var i = 0; i < 9; i++)
        {
            var provider = providers[i / 3];
            var service = services[(i + 1) % services.Length];
            AddAppt(provider, service, todayLocal.AddDays(1), tomorrowHours[i % 3], AppointmentStatus.Confirmed, PaymentStatus.Unpaid);
        }

        // 36 appointments on days [-30..-1] and [+2..+7] (1 per day at 10:00) + 3 extra at 17:00 on days [-3..-1] = 60 total.
        var dayOffsets = Enumerable.Range(-30, 30).Concat(Enumerable.Range(2, 6)).ToArray();
        for (var i = 0; i < dayOffsets.Length; i++)
        {
            var offset = dayOffsets[i];
            var provider = providers[i % providers.Length];
            var service = services[i % services.Length];
            var status = offset < 0
                ? (i % 6 == 0 ? AppointmentStatus.NoShow : i % 9 == 0 ? AppointmentStatus.Cancelled : AppointmentStatus.Completed)
                : (i % 2 == 0 ? AppointmentStatus.Confirmed : AppointmentStatus.Pending);
            var payment = status == AppointmentStatus.Completed ? PaymentStatus.PaidAtDesk : PaymentStatus.Unpaid;
            AddAppt(provider, service, todayLocal.AddDays(offset), 10, status, payment);
        }

        for (var offset = -3; offset <= -1; offset++)
        {
            var provider = providers[(offset + 3) % providers.Length];
            var service = services[(offset + 4) % services.Length];
            AddAppt(provider, service, todayLocal.AddDays(offset), 17, AppointmentStatus.Completed, PaymentStatus.PaidAtDesk);
        }

        db.Appointments.AddRange(appointments);
        await db.SaveChangesAsync();

        return (services[1], providers[0]);
    }

    private static Service CreateService(
        string nameAr,
        string nameEn,
        int durationMinutes,
        int bufferMinutes,
        decimal price,
        int displayOrder,
        DateTime nowUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            NameAr = nameAr,
            NameEn = nameEn,
            DurationMinutes = durationMinutes,
            BufferMinutes = bufferMinutes,
            Price = price,
            IsActive = true,
            DisplayOrder = displayOrder,
            CreatedAtUtc = nowUtc
        };

    private static Provider CreateProvider(string nameAr, string nameEn, int displayOrder, DateTime nowUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            NameAr = nameAr,
            NameEn = nameEn,
            IsActive = true,
            DisplayOrder = displayOrder,
            CreatedAtUtc = nowUtc
        };
}
