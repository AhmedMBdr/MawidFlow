using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MawidFlow.IntegrationTests.BookingAndNotifications;

[Trait("Category", "BookingAndNotifications")]
public sealed class NotificationPipelineTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    // 2026-12-20 is Sunday (Africa/Cairo UTC+2 winter).
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 20, 8, 0, 0, TimeSpan.Zero);

    public async Task InitializeAsync()
    {
        await BookingTestData.ResetDatabaseAsync(fixture);
        await using var db = fixture.CreateDbContext();
        await db.RefreshTokens.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private MawidFlowWebApplicationFactory CreateFactory(
        AdjustableTimeProvider? time = null,
        StubEmailSender? emailSender = null,
        bool demoEnabled = false,
        IReadOnlyDictionary<string, string?>? extraSettings = null)
    {
        var clock = time ?? new AdjustableTimeProvider(FixedUtcNow);
        var sender = emailSender ?? new StubEmailSender();

        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["MawidFlow:Demo:Enabled"] = demoEnabled ? "true" : "false",
            ["Bootstrap:AdminEmail"] = "bootstrap-admin@mawidflow.test",
            ["Bootstrap:AdminPassword"] = "BootstrapAdmin123!"
        };

        if (extraSettings is not null)
        {
            foreach (var (key, value) in extraSettings)
            {
                settings[key] = value;
            }
        }

        return new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            settings: settings,
            configureServices: services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);

                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);
            });
    }

    [Fact]
    public async Task BookingLatency_With5SecondResendDelayAnd500Failure_StaysUnder500msP95AndIsolated()
    {
        var emailSender = new StubEmailSender
        {
            Delay = TimeSpan.Zero,
            DefaultResult = new EmailSendResult(Succeeded: true, ProviderMessageId: "warmup-1")
        };

        await using var factory = CreateFactory(emailSender: emailSender);
        using var client = BookingTestData.CreateClient(factory);

        var schedule = await BookingTestData.SeedScheduleAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10,
            shifts:
            [
                (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)),
                (DayOfWeek.Tuesday, new TimeOnly(9, 0), new TimeOnly(17, 0)),
                (DayOfWeek.Wednesday, new TimeOnly(9, 0), new TimeOnly(17, 0))
            ]);

        // Warm up EF Core, Npgsql pool, slot engine, and background dispatcher before timing.
        var warmupResp = await client.PostAsJsonAsync(
            "/api/public/bookings",
            new CreatePublicBookingRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                new DateTime(2026, 12, 23, 7, 0, 0, DateTimeKind.Utc),
                "Warmup Patient",
                "+20",
                "01009990000",
                "warmup@example.com",
                "en"),
            BookingTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, warmupResp.StatusCode);
        var warmupDto = await warmupResp.Content.ReadFromJsonAsync<CreatePublicBookingResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(warmupDto);

        await emailSender.WaitForCallsAsync(1);
        await WaitForEmailLogAsync(
            l => l.Status == NotificationStatus.Sent && l.Recipient == "warmup@example.com");
        emailSender.Reset();

        // Simulate slow failing Resend API (5,000 ms delay + HTTP 500 failure).
        emailSender.Delay = TimeSpan.FromSeconds(5);
        emailSender.DefaultResult = new EmailSendResult(Succeeded: false, Error: "Resend HTTP 500: Upstream failure");

        const int timedCount = 20;
        var latenciesMs = new List<double>(timedCount);
        var referenceCodes = new List<string>(timedCount);
        var mondayStart = new DateTime(2026, 12, 21, 7, 0, 0, DateTimeKind.Utc);
        var tuesdayStart = new DateTime(2026, 12, 22, 7, 0, 0, DateTimeKind.Utc);

        for (var i = 0; i < timedCount; i++)
        {
            var dayBase = i < 10 ? mondayStart : tuesdayStart;
            var slotStart = dayBase.AddMinutes((i % 10) * 45);
            var req = new CreatePublicBookingRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                slotStart,
                $"Patient {i}",
                "+20",
                $"0100100{i:D4}",
                $"patient{i}@example.com",
                "en");

            var sw = Stopwatch.StartNew();
            var resp = await client.PostAsJsonAsync("/api/public/bookings", req, BookingTestData.JsonOptions);
            sw.Stop();

            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            var dto = await resp.Content.ReadFromJsonAsync<CreatePublicBookingResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(dto);

            latenciesMs.Add(sw.Elapsed.TotalMilliseconds);
            referenceCodes.Add(dto.ReferenceCode);
        }

        latenciesMs.Sort();
        var p95Index = (int)Math.Ceiling(latenciesMs.Count * 0.95) - 1;
        var p95Ms = latenciesMs[p95Index];
        var maxMs = latenciesMs[^1];

        Assert.True(p95Ms <= 500.0, $"Expected p95 <= 500 ms, got {p95Ms:F2} ms (max {maxMs:F2} ms).");
        Assert.True(maxMs < 5000.0, $"Expected max < 5000 ms, got {maxMs:F2} ms.");

        // Background dispatcher handles the 5s Resend delay + 500 failure asynchronously without affecting HTTP.
        await emailSender.WaitForCallsAsync(1, TimeSpan.FromSeconds(10));

        await using var verifyDb = fixture.CreateDbContext();
        var firstAppointment = await verifyDb.Appointments.AsNoTracking()
            .SingleAsync(a => a.ReferenceCode == referenceCodes[0]);
        var firstEmailLog = await WaitForEmailLogAsync(
            l => l.AppointmentId == firstAppointment.Id
                 && l.Channel == NotificationChannel.Email
                 && l.AttemptCount == 1);

        Assert.Equal(NotificationStatus.Pending, firstEmailLog.Status);
        Assert.Equal("Resend HTTP 500: Upstream failure", firstEmailLog.LastError);
        Assert.NotNull(firstEmailLog.NextAttemptAtUtc);
        Assert.Null(firstEmailLog.SentAtUtc);
        Assert.Equal(timedCount + 1, await verifyDb.Appointments.CountAsync());
    }

    [Fact]
    public async Task Dispatcher_PermanentResendFailure_Records5AttemptsWithBackoff_AndMarksFailed()
    {
        const string secretKey = "re_secret_test_key";
        var clock = new AdjustableTimeProvider(FixedUtcNow);
        var emailSender = new StubEmailSender();

        for (var i = 1; i <= 4; i++)
        {
            emailSender.EnqueueResult(new EmailSendResult(false, Error: $"Resend HTTP 500: Failure #{i}"));
        }

        emailSender.EnqueueResult(new EmailSendResult(
            false,
            Error: $"Resend HTTP 500: {secretKey} " + new string('x', 1200)));

        await using var factory = CreateFactory(
            time: clock,
            emailSender: emailSender,
            extraSettings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Resend:ApiKey"] = secretKey
            });

        var (_, appointment, customer) = await SeedBookingEntitiesAsync(factory.Services);
        var emailLog = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Pending,
            recipient: "backoff@example.com",
            createdAtUtc: FixedUtcNow.UtcDateTime,
            nextAttemptAtUtc: FixedUtcNow.UtcDateTime);

        var expectedDelays = new[]
        {
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(5),
            TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(2)
        };

        for (var i = 0; i < expectedDelays.Length; i++)
        {
            var attemptUtc = clock.GetUtcNow().UtcDateTime;
            await ProcessNotificationAsync(factory.Services, emailLog.Id);

            await using var db = fixture.CreateDbContext();
            var persisted = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == emailLog.Id);
            Assert.Equal(NotificationStatus.Pending, persisted.Status);
            Assert.Equal((short)(i + 1), persisted.AttemptCount);
            Assert.Equal(attemptUtc + expectedDelays[i], persisted.NextAttemptAtUtc);
            Assert.NotNull(persisted.LastError);
            Assert.InRange(persisted.LastError.Length, 1, 1000);
            Assert.Null(persisted.SentAtUtc);

            // Must not retry before NextAttemptAtUtc is reached.
            clock.Advance(expectedDelays[i] - TimeSpan.FromSeconds(1));
            await ProcessNotificationAsync(factory.Services, emailLog.Id);
            Assert.Equal(i + 1, emailSender.CallCount);

            clock.Advance(TimeSpan.FromSeconds(1));
        }

        // 5th failure transitions to Failed and clears NextAttemptAtUtc.
        await ProcessNotificationAsync(factory.Services, emailLog.Id);

        await using var finalDb = fixture.CreateDbContext();
        var failedLog = await finalDb.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == emailLog.Id);
        Assert.Equal(5, emailSender.CallCount);
        Assert.Equal(NotificationStatus.Failed, failedLog.Status);
        Assert.Equal((short)5, failedLog.AttemptCount);
        Assert.Null(failedLog.NextAttemptAtUtc);
        Assert.Null(failedLog.SentAtUtc);
        Assert.NotNull(failedLog.LastError);
        Assert.Equal(1000, failedLog.LastError.Length);
        Assert.DoesNotContain(secretKey, failedLog.LastError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Dispatcher_DailyCap95_Defers96thEmailToNextUtcMidnight_AndSendsNextDay()
    {
        var initialUtc = new DateTimeOffset(2026, 12, 20, 18, 30, 0, TimeSpan.Zero);
        var nextUtcMidnight = new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc);
        var clock = new AdjustableTimeProvider(initialUtc);
        var emailSender = new StubEmailSender
        {
            DefaultResult = new EmailSendResult(Succeeded: true, ProviderMessageId: "re_cap_ok")
        };

        await using var factory = CreateFactory(time: clock, emailSender: emailSender);
        var (_, appointment, customer) = await SeedBookingEntitiesAsync(factory.Services);

        await using (var db = fixture.CreateDbContext())
        {
            for (var i = 0; i < 95; i++)
            {
                db.NotificationLogs.Add(CreateEmailLogEntity(
                    appointment.Id,
                    customer.Id,
                    $"sent{i}@example.com",
                    NotificationStatus.Sent,
                    attemptCount: 1,
                    createdAtUtc: initialUtc.UtcDateTime.AddHours(-2),
                    sentAtUtc: new DateTime(2026, 12, 20, 0, 5, 0, DateTimeKind.Utc).AddMinutes(i)));
            }

            // Yesterday's Sent email and today's Suppressed email must not count toward today's cap.
            db.NotificationLogs.Add(CreateEmailLogEntity(
                appointment.Id,
                customer.Id,
                "yesterday@example.com",
                NotificationStatus.Sent,
                attemptCount: 1,
                createdAtUtc: new DateTime(2026, 12, 19, 23, 0, 0, DateTimeKind.Utc),
                sentAtUtc: new DateTime(2026, 12, 19, 23, 59, 59, DateTimeKind.Utc)));

            db.NotificationLogs.Add(CreateEmailLogEntity(
                appointment.Id,
                customer.Id,
                "suppressed@example.com",
                NotificationStatus.Suppressed,
                attemptCount: 0,
                createdAtUtc: initialUtc.UtcDateTime.AddMinutes(-30)));

            await db.SaveChangesAsync();
        }

        var pending96 = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Pending,
            recipient: "deferred96@example.com",
            createdAtUtc: initialUtc.UtcDateTime,
            nextAttemptAtUtc: initialUtc.UtcDateTime);

        await ProcessNotificationAsync(factory.Services, pending96.Id);

        await using (var db = fixture.CreateDbContext())
        {
            var deferred = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == pending96.Id);
            Assert.Equal(0, emailSender.CallCount);
            Assert.Equal(NotificationStatus.Pending, deferred.Status);
            Assert.Equal(nextUtcMidnight, deferred.NextAttemptAtUtc);
            Assert.Equal((short)0, deferred.AttemptCount);
            Assert.Null(deferred.SentAtUtc);
        }

        clock.SetUtcNow(new DateTimeOffset(nextUtcMidnight, TimeSpan.Zero));
        await ProcessNotificationAsync(factory.Services, pending96.Id);

        await using (var db = fixture.CreateDbContext())
        {
            var sent = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == pending96.Id);
            Assert.Equal(1, emailSender.CallCount);
            Assert.Equal(NotificationStatus.Sent, sent.Status);
            Assert.Equal(nextUtcMidnight, sent.SentAtUtc);
            Assert.Equal((short)1, sent.AttemptCount);
            Assert.Null(sent.NextAttemptAtUtc);
            Assert.Equal("re_cap_ok", sent.ProviderMessageId);
        }
    }

    [Fact]
    public async Task Dispatcher_DemoEnabled_SuppressesNonAllowlisted_AndDoesNotConsumeDailyCap()
    {
        var clock = new AdjustableTimeProvider(FixedUtcNow);
        var emailSender = new StubEmailSender
        {
            DefaultResult = new EmailSendResult(Succeeded: true, ProviderMessageId: "re_demo_ok")
        };

        await using var factory = CreateFactory(
            time: clock,
            emailSender: emailSender,
            demoEnabled: true,
            extraSettings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Resend:DemoAllowlist:0"] = "allowed@mawidflow.test"
            });

        var (_, appointment, customer) = await SeedBookingEntitiesAsync(factory.Services);

        // Seed 94 Sent rows today so only 1 daily-cap slot remains.
        await using (var db = fixture.CreateDbContext())
        {
            for (var i = 0; i < 94; i++)
            {
                db.NotificationLogs.Add(CreateEmailLogEntity(
                    appointment.Id,
                    customer.Id,
                    $"seeded{i}@mawidflow.test",
                    NotificationStatus.Sent,
                    attemptCount: 1,
                    createdAtUtc: FixedUtcNow.UtcDateTime.AddHours(-2),
                    sentAtUtc: new DateTime(2026, 12, 20, 0, 5, 0, DateTimeKind.Utc).AddMinutes(i)));
            }

            await db.SaveChangesAsync();
        }

        var blockedLog = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Pending,
            recipient: "blocked@example.com",
            createdAtUtc: FixedUtcNow.UtcDateTime,
            nextAttemptAtUtc: FixedUtcNow.UtcDateTime);

        var allowedLog = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingConfirmed,
            NotificationStatus.Pending,
            recipient: "allowed@mawidflow.test",
            createdAtUtc: FixedUtcNow.UtcDateTime,
            nextAttemptAtUtc: FixedUtcNow.UtcDateTime);

        await ProcessNotificationAsync(factory.Services, blockedLog.Id);

        await using (var db = fixture.CreateDbContext())
        {
            var blocked = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == blockedLog.Id);
            Assert.Equal(NotificationStatus.Suppressed, blocked.Status);
            Assert.Null(blocked.NextAttemptAtUtc);
            Assert.Equal((short)0, blocked.AttemptCount);
            Assert.Equal(0, emailSender.CallCount);
        }

        // If Suppressed had consumed the 95th cap slot, allowed@mawidflow.test would be deferred.
        await ProcessNotificationAsync(factory.Services, allowedLog.Id);

        await using (var db = fixture.CreateDbContext())
        {
            var allowed = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == allowedLog.Id);
            Assert.Equal(NotificationStatus.Sent, allowed.Status);
            Assert.Equal(FixedUtcNow.UtcDateTime, allowed.SentAtUtc);
            Assert.Equal((short)1, allowed.AttemptCount);
            Assert.Equal("re_demo_ok", allowed.ProviderMessageId);
            Assert.Equal(1, emailSender.CallCount);
        }
    }

    [Fact]
    public async Task Sweep_EnforcesConstantTimeCronKey_RecoversDuePendingEmails_AndPurges90dLogsAnd30dTokens()
    {
        // 1. Empty Cron:Key rejects every sweep request with 401 unauthenticated.
        await using (var emptyKeyFactory = CreateFactory(
            extraSettings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Cron:Key"] = string.Empty
            }))
        {
            using var emptyKeyClient = BookingTestData.CreateClient(emptyKeyFactory);
            var missingResp = await emptyKeyClient.PostAsync("/api/internal/notifications/sweep", null);
            await AssertProblemAsync(missingResp, HttpStatusCode.Unauthorized, "unauthenticated");

            using var withHeaderReq = new HttpRequestMessage(HttpMethod.Post, "/api/internal/notifications/sweep");
            withHeaderReq.Headers.Add("X-MWF-Cron-Key", "any-key");
            var withHeaderResp = await emptyKeyClient.SendAsync(withHeaderReq);
            await AssertProblemAsync(withHeaderResp, HttpStatusCode.Unauthorized, "unauthenticated");
        }

        // 2. Valid Cron:Key enforces constant-time match, recovers due Pending emails, and purges old logs/tokens.
        const string validCronKey = "phase4-cron-secret-key-01";
        var nowUtc = FixedUtcNow.UtcDateTime;
        var clock = new AdjustableTimeProvider(FixedUtcNow);
        var emailSender = new StubEmailSender
        {
            DefaultResult = new EmailSendResult(Succeeded: true, ProviderMessageId: "re_sweep_ok")
        };

        await using var factory = CreateFactory(
            time: clock,
            emailSender: emailSender,
            extraSettings: new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Cron:Key"] = validCronKey
            });
        using var client = BookingTestData.CreateClient(factory);

        var missingHeaderResp = await client.PostAsync("/api/internal/notifications/sweep", null);
        await AssertProblemAsync(missingHeaderResp, HttpStatusCode.Unauthorized, "unauthenticated");

        using (var wrongKeyReq = new HttpRequestMessage(HttpMethod.Post, "/api/internal/notifications/sweep"))
        {
            wrongKeyReq.Headers.Add("X-MWF-Cron-Key", "phase4-cron-secret-key-02");
            var wrongKeyResp = await client.SendAsync(wrongKeyReq);
            await AssertProblemAsync(wrongKeyResp, HttpStatusCode.Unauthorized, "unauthenticated");
        }

        var staffUser = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        var (_, appointment, customer) = await SeedBookingEntitiesAsync(factory.Services);

        // Insert due Pending email directly into PostgreSQL without touching INotificationQueue.
        var dueEmail = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Pending,
            recipient: "recover@example.com",
            createdAtUtc: nowUtc.AddMinutes(-10),
            nextAttemptAtUtc: nowUtc.AddMinutes(-5));

        var futureEmail = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Pending,
            recipient: "future@example.com",
            createdAtUtc: nowUtc.AddMinutes(-10),
            nextAttemptAtUtc: nowUtc.AddMinutes(10));

        var old91Log = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Sent,
            recipient: "old91@example.com",
            createdAtUtc: nowUtc.AddDays(-91),
            sentAtUtc: nowUtc.AddDays(-91),
            attemptCount: 1);

        var kept89Log = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Sent,
            recipient: "kept89@example.com",
            createdAtUtc: nowUtc.AddDays(-89),
            sentAtUtc: nowUtc.AddDays(-89),
            attemptCount: 1);

        var expired31Token = CreateRefreshToken(staffUser.Id, new string('a', 64), nowUtc.AddDays(-38), nowUtc.AddDays(-31));
        var expired29Token = CreateRefreshToken(staffUser.Id, new string('b', 64), nowUtc.AddDays(-36), nowUtc.AddDays(-29));
        var activeToken = CreateRefreshToken(staffUser.Id, new string('c', 64), nowUtc.AddDays(-1), nowUtc.AddDays(6));

        await using (var db = fixture.CreateDbContext())
        {
            db.RefreshTokens.AddRange(expired31Token, expired29Token, activeToken);
            await db.SaveChangesAsync();
        }

        using var validReq = new HttpRequestMessage(HttpMethod.Post, "/api/internal/notifications/sweep");
        validReq.Headers.Add("X-MWF-Cron-Key", validCronKey);
        var sweepResp = await client.SendAsync(validReq);

        Assert.Equal(HttpStatusCode.OK, sweepResp.StatusCode);
        var sweepDto = await sweepResp.Content.ReadFromJsonAsync<NotificationSweepResponse>(BookingTestData.JsonOptions);
        Assert.NotNull(sweepDto);
        Assert.Equal(1, sweepDto.Enqueued);
        Assert.Equal(1, sweepDto.Purged);
        Assert.Equal(1, sweepDto.PurgedRefreshTokens);

        await emailSender.WaitForCallsAsync(1);
        var recovered = await WaitForEmailLogAsync(
            l => l.Id == dueEmail.Id && l.Status == NotificationStatus.Sent);

        Assert.Equal((short)1, recovered.AttemptCount);
        Assert.NotNull(recovered.SentAtUtc);
        Assert.Equal("recover@example.com", Assert.Single(emailSender.Calls).To);

        await using var verifyDb = fixture.CreateDbContext();
        var futurePersisted = await verifyDb.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == futureEmail.Id);
        Assert.Equal(NotificationStatus.Pending, futurePersisted.Status);
        Assert.Equal((short)0, futurePersisted.AttemptCount);

        Assert.False(await verifyDb.NotificationLogs.AnyAsync(n => n.Id == old91Log.Id));
        Assert.True(await verifyDb.NotificationLogs.AnyAsync(n => n.Id == kept89Log.Id));

        Assert.False(await verifyDb.RefreshTokens.AnyAsync(t => t.Id == expired31Token.Id));
        Assert.True(await verifyDb.RefreshTokens.AnyAsync(t => t.Id == expired29Token.Id));
        Assert.True(await verifyDb.RefreshTokens.AnyAsync(t => t.Id == activeToken.Id));
    }

    [Fact]
    public async Task AdminOutbox_WhatsAppLinksOpenedListAndRetry_EnforceRbacAndTransitions()
    {
        var realNow = DateTime.UtcNow;
        var baseUtc = new DateTimeOffset(
            realNow.Year,
            realNow.Month,
            realNow.Day,
            realNow.Hour,
            realNow.Minute,
            realNow.Second,
            TimeSpan.Zero).AddMinutes(-10);
        var clock = new AdjustableTimeProvider(baseUtc);
        var emailSender = new StubEmailSender
        {
            DefaultResult = new EmailSendResult(Succeeded: true, ProviderMessageId: "re_retry_ok")
        };

        await using var factory = CreateFactory(time: clock, emailSender: emailSender);
        var (schedule, appointment, customer) = await SeedBookingEntitiesAsync(
            factory.Services,
            customerFullName: "فاطمة الزهراء",
            customerPhoneNormalized: "+201001234567",
            referenceCode: "MWF-2026-4401");

        var t1 = baseUtc.UtcDateTime.AddHours(-3);
        var t2 = baseUtc.UtcDateTime.AddHours(-2);

        var emailSentLog = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingCreated,
            NotificationStatus.Sent,
            recipient: "sara.ahmed@example.com",
            createdAtUtc: t1,
            sentAtUtc: t1,
            attemptCount: 1);

        var emailFailedLog = await SeedNotificationLogAsync(
            appointment.Id,
            customer.Id,
            NotificationChannel.Email,
            NotificationTemplateKey.BookingConfirmed,
            NotificationStatus.Failed,
            recipient: "ali@example.com",
            createdAtUtc: t2,
            attemptCount: 5,
            lastError: "Resend HTTP 500");

        using var anonClient = BookingTestData.CreateClient(factory);
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        var (receptionistClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        var (providerClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Provider, ProviderLink.Active);

        using (adminClient)
        using (receptionistClient)
        using (providerClient)
        {
            // RBAC: anonymous -> 401, Provider -> 403 on all 4 admin notification endpoints.
            foreach (var (client, expectedStatus) in new[]
            {
                (anonClient, HttpStatusCode.Unauthorized),
                (providerClient, HttpStatusCode.Forbidden)
            })
            {
                var createWa = await client.PostAsJsonAsync(
                    $"/api/admin/appointments/{appointment.Id}/whatsapp-links",
                    new CreateWhatsAppLinkRequest(NotificationTemplateKey.AppointmentReminder),
                    BookingTestData.JsonOptions);
                Assert.Equal(expectedStatus, createWa.StatusCode);

                var listResp = await client.GetAsync("/api/admin/notifications");
                Assert.Equal(expectedStatus, listResp.StatusCode);

                var openedResp = await client.PostAsync($"/api/admin/notifications/{emailFailedLog.Id}/opened", null);
                Assert.Equal(expectedStatus, openedResp.StatusCode);

                var retryResp = await client.PostAsync($"/api/admin/notifications/{emailFailedLog.Id}/retry", null);
                Assert.Equal(expectedStatus, retryResp.StatusCode);
            }

            // Receptionist creates WhatsApp AppointmentReminder link for Arabic customer -> 201 Generated.
            var t3 = clock.GetUtcNow().UtcDateTime;
            var createWa1Resp = await receptionistClient.PostAsJsonAsync(
                $"/api/admin/appointments/{appointment.Id}/whatsapp-links",
                new CreateWhatsAppLinkRequest(NotificationTemplateKey.AppointmentReminder),
                BookingTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.Created, createWa1Resp.StatusCode);

            var wa1 = await createWa1Resp.Content.ReadFromJsonAsync<WhatsAppLinkResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(wa1);
            Assert.Equal($"/api/admin/notifications/{wa1.NotificationId}", createWa1Resp.Headers.Location?.ToString());
            Assert.StartsWith("https://wa.me/201001234567?text=", wa1.Url, StringComparison.Ordinal);

            var decodedWaText = Uri.UnescapeDataString(wa1.Url.Split("?text=")[1]);
            Assert.Contains("فاطمة الزهراء", decodedWaText, StringComparison.Ordinal);
            Assert.Contains("MWF-2026-4401", decodedWaText, StringComparison.Ordinal);
            Assert.Contains(schedule.Service.NameAr, decodedWaText, StringComparison.Ordinal);

            await using (var db = fixture.CreateDbContext())
            {
                var persistedWa = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == wa1.NotificationId);
                Assert.Equal(NotificationChannel.WhatsAppLink, persistedWa.Channel);
                Assert.Equal(NotificationTemplateKey.AppointmentReminder, persistedWa.TemplateKey);
                Assert.Equal(NotificationStatus.Generated, persistedWa.Status);
                Assert.Equal("ar", persistedWa.Locale);
                Assert.Equal(wa1.Url, persistedWa.Body);
                Assert.Null(persistedWa.Subject);
            }

            // Admin creates a second WhatsApp link 5 minutes later so list has both Generated and Opened rows.
            clock.Advance(TimeSpan.FromMinutes(5));
            var createWa2Resp = await adminClient.PostAsJsonAsync(
                $"/api/admin/appointments/{appointment.Id}/whatsapp-links",
                new CreateWhatsAppLinkRequest(NotificationTemplateKey.BookingConfirmed),
                BookingTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.Created, createWa2Resp.StatusCode);
            var wa2 = await createWa2Resp.Content.ReadFromJsonAsync<WhatsAppLinkResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(wa2);

            // Admin marks wa1 Opened -> 204; marking an Email row Opened -> 409 invalid-transition.
            var markOpenedResp = await adminClient.PostAsync($"/api/admin/notifications/{wa1.NotificationId}/opened", null);
            Assert.Equal(HttpStatusCode.NoContent, markOpenedResp.StatusCode);

            await using (var db = fixture.CreateDbContext())
            {
                var openedRow = await db.NotificationLogs.AsNoTracking().SingleAsync(n => n.Id == wa1.NotificationId);
                Assert.Equal(NotificationStatus.Opened, openedRow.Status);
            }

            var invalidOpenedResp = await adminClient.PostAsync($"/api/admin/notifications/{emailSentLog.Id}/opened", null);
            await AssertProblemAsync(invalidOpenedResp, HttpStatusCode.Conflict, "invalid-transition");

            // Both Admin & Receptionist can list outbox; verify newest-first order, recipient masking, and url projection.
            var adminListResp = await adminClient.GetAsync("/api/admin/notifications");
            Assert.Equal(HttpStatusCode.OK, adminListResp.StatusCode);
            var list = await adminListResp.Content.ReadFromJsonAsync<NotificationListResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(list);
            Assert.Equal(4, list.Total);
            Assert.Equal([wa2.NotificationId, wa1.NotificationId, emailFailedLog.Id, emailSentLog.Id],
                list.Items.Select(i => i.Id).ToArray());

            Assert.Equal(wa2.Url, list.Items[0].Url);
            Assert.Equal("***4567", list.Items[0].Recipient);
            Assert.Equal(wa1.Url, list.Items[1].Url);
            Assert.Equal(NotificationStatus.Opened, list.Items[1].Status);
            Assert.Null(list.Items[2].Url);
            Assert.Equal("a***@example.com", list.Items[2].Recipient);
            Assert.Null(list.Items[3].Url);
            Assert.Equal("s***@example.com", list.Items[3].Recipient);

            var receptionistListResp = await receptionistClient.GetAsync("/api/admin/notifications?channel=Email");
            Assert.Equal(HttpStatusCode.OK, receptionistListResp.StatusCode);
            var emailOnly = await receptionistListResp.Content.ReadFromJsonAsync<NotificationListResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(emailOnly);
            Assert.Equal(2, emailOnly.Total);
            Assert.All(emailOnly.Items, item => Assert.Equal(NotificationChannel.Email, item.Channel));

            var failedOnlyResp = await adminClient.GetAsync("/api/admin/notifications?status=Failed");
            Assert.Equal(HttpStatusCode.OK, failedOnlyResp.StatusCode);
            var failedOnly = await failedOnlyResp.Content.ReadFromJsonAsync<NotificationListResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(failedOnly);
            Assert.Equal(emailFailedLog.Id, Assert.Single(failedOnly.Items).Id);

            var waOpenedResp = await adminClient.GetAsync("/api/admin/notifications?channel=WhatsAppLink&status=Opened");
            Assert.Equal(HttpStatusCode.OK, waOpenedResp.StatusCode);
            var waOpened = await waOpenedResp.Content.ReadFromJsonAsync<NotificationListResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(waOpened);
            Assert.Equal(wa1.NotificationId, Assert.Single(waOpened.Items).Id);

            var rangeUrl = $"/api/admin/notifications?fromUtc={Uri.EscapeDataString(t2.ToString("O"))}&toUtc={Uri.EscapeDataString(t3.ToString("O"))}";
            var rangeResp = await adminClient.GetAsync(rangeUrl);
            Assert.Equal(HttpStatusCode.OK, rangeResp.StatusCode);
            var rangeList = await rangeResp.Content.ReadFromJsonAsync<NotificationListResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(rangeList);
            Assert.Equal([wa1.NotificationId, emailFailedLog.Id], rangeList.Items.Select(i => i.Id).ToArray());

            // Receptionist retries Failed email -> 200 (reset Pending, AttemptCount=0), background dispatcher sends -> Sent.
            var retryFailedResp = await receptionistClient.PostAsync($"/api/admin/notifications/{emailFailedLog.Id}/retry", null);
            Assert.Equal(HttpStatusCode.OK, retryFailedResp.StatusCode);
            var retriedDto = await retryFailedResp.Content.ReadFromJsonAsync<NotificationItemResponse>(BookingTestData.JsonOptions);
            Assert.NotNull(retriedDto);
            Assert.Equal(NotificationStatus.Pending, retriedDto.Status);
            Assert.Equal((short)0, retriedDto.AttemptCount);
            Assert.Null(retriedDto.LastError);
            Assert.Equal("a***@example.com", retriedDto.Recipient);
            Assert.Null(retriedDto.Url);

            await emailSender.WaitForCallsAsync(1);
            var sentAfterRetry = await WaitForEmailLogAsync(
                l => l.Id == emailFailedLog.Id && l.Status == NotificationStatus.Sent);
            Assert.Equal((short)1, sentAfterRetry.AttemptCount);
            Assert.Null(sentAfterRetry.LastError);
            Assert.NotNull(sentAfterRetry.SentAtUtc);

            // Retry on Sent email or WhatsAppLink -> 409 invalid-transition.
            var retrySentResp = await adminClient.PostAsync($"/api/admin/notifications/{emailSentLog.Id}/retry", null);
            await AssertProblemAsync(retrySentResp, HttpStatusCode.Conflict, "invalid-transition");

            var retryWaResp = await adminClient.PostAsync($"/api/admin/notifications/{wa1.NotificationId}/retry", null);
            await AssertProblemAsync(retryWaResp, HttpStatusCode.Conflict, "invalid-transition");
        }
    }

    private async Task<(SeededBookingSchedule Schedule, Appointment Appointment, Customer Customer)> SeedBookingEntitiesAsync(
        IServiceProvider sp,
        string customerFullName = "Test Customer",
        string? customerPhoneNormalized = null,
        string? referenceCode = null)
    {
        var schedule = await BookingTestData.SeedScheduleAsync(sp);
        var customer = await CatalogTestData.SeedCustomerAsync(
            sp,
            fullName: customerFullName,
            phoneNormalized: customerPhoneNormalized);
        var appointment = await CatalogTestData.SeedAppointmentAsync(
            sp,
            schedule.Provider.Id,
            schedule.Service.Id,
            customer.Id,
            new DateTime(2026, 12, 21, 8, 0, 0, DateTimeKind.Utc),
            referenceCode: referenceCode);

        return (schedule, appointment, customer);
    }

    private async Task<NotificationLog> SeedNotificationLogAsync(
        Guid appointmentId,
        Guid customerId,
        NotificationChannel channel,
        NotificationTemplateKey templateKey,
        NotificationStatus status,
        string recipient,
        DateTime createdAtUtc,
        DateTime? nextAttemptAtUtc = null,
        DateTime? sentAtUtc = null,
        short attemptCount = 0,
        string? lastError = null)
    {
        var log = CreateEmailLogEntity(
            appointmentId,
            customerId,
            recipient,
            status,
            attemptCount,
            createdAtUtc,
            nextAttemptAtUtc,
            sentAtUtc,
            lastError,
            channel,
            templateKey);

        await using var db = fixture.CreateDbContext();
        db.NotificationLogs.Add(log);
        await db.SaveChangesAsync();
        return log;
    }

    private static NotificationLog CreateEmailLogEntity(
        Guid appointmentId,
        Guid customerId,
        string recipient,
        NotificationStatus status,
        short attemptCount,
        DateTime createdAtUtc,
        DateTime? nextAttemptAtUtc = null,
        DateTime? sentAtUtc = null,
        string? lastError = null,
        NotificationChannel channel = NotificationChannel.Email,
        NotificationTemplateKey templateKey = NotificationTemplateKey.BookingCreated) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            AppointmentId = appointmentId,
            CustomerId = customerId,
            Channel = channel,
            TemplateKey = templateKey,
            Locale = "en",
            Recipient = recipient,
            Subject = channel == NotificationChannel.Email ? "Booking Update" : null,
            Body = channel == NotificationChannel.Email ? "<p>Booking Update</p>" : "https://wa.me/201001234567?text=hi",
            Status = status,
            AttemptCount = attemptCount,
            NextAttemptAtUtc = nextAttemptAtUtc,
            LastError = lastError,
            ProviderMessageId = status == NotificationStatus.Sent ? "seeded-msg" : null,
            CreatedAtUtc = createdAtUtc,
            SentAtUtc = sentAtUtc
        };

    private static RefreshToken CreateRefreshToken(
        Guid userId,
        string tokenHash,
        DateTime createdAtUtc,
        DateTime expiresAtUtc) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            TokenHash = tokenHash,
            FamilyId = Guid.CreateVersion7(),
            CreatedAtUtc = createdAtUtc,
            ExpiresAtUtc = expiresAtUtc,
            CreatedByIp = "127.0.0.1"
        };

    private static async Task ProcessNotificationAsync(IServiceProvider sp, Guid notificationLogId)
    {
        await using var scope = sp.CreateAsyncScope();
        var processor = scope.ServiceProvider.GetRequiredService<INotificationDispatchProcessor>();
        await processor.ProcessAsync(notificationLogId);
    }

    private async Task<NotificationLog> WaitForEmailLogAsync(Func<NotificationLog, bool> predicate)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            await using var db = fixture.CreateDbContext();
            var logs = await db.NotificationLogs.AsNoTracking().ToListAsync();
            var match = logs.FirstOrDefault(predicate);
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(25);
        }

        throw new TimeoutException("Timed out waiting for expected NotificationLog state in PostgreSQL.");
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("code").GetString());
        Assert.Equal($"urn:mawidflow:problem:{expectedCode}", doc.RootElement.GetProperty("type").GetString());
    }
}
