using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Demo;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.BookingAndNotifications;
using MawidFlow.IntegrationTests.ConcurrencyAndStaffOps;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace MawidFlow.IntegrationTests.Demo;

[Trait("Category", "Demo")]
public sealed class DemoPersonaAndResetTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    private const string DemoPassword = "DemoPersona#12345";
    private const string CronSecret = "demo-cron-secret-key-01";
    private static readonly DateTimeOffset DefaultClockUtc = new(2026, 12, 21, 8, 0, 0, TimeSpan.Zero);

    public Task InitializeAsync() => StaffOpsTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    private MawidFlowWebApplicationFactory CreateDemoFactory(
        AdjustableTimeProvider? clock = null,
        bool enableDemoStartupSeed = false,
        bool rateLimitingEnabled = false,
        string? personaPassword = DemoPassword,
        string? cronKey = CronSecret)
    {
        var time = clock ?? new AdjustableTimeProvider(DefaultClockUtc);
        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["MawidFlow:Demo:Enabled"] = "true",
            ["RateLimiting:Enabled"] = rateLimitingEnabled ? "true" : "false",
            ["Demo:PersonaPassword"] = personaPassword,
            ["Cron:Key"] = cronKey
        };

        return new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            settings: settings,
            configureServices: services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(time);

                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.TimeProvider = time;
                    options.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, parameters) =>
                    {
                        var now = time.GetUtcNow().UtcDateTime;
                        var skew = parameters.ClockSkew;
                        return expires.HasValue
                            && now <= expires.Value + skew
                            && (!notBefore.HasValue || now >= notBefore.Value - skew);
                    };
                });
            },
            enableDemoStartupSeed: enableDemoStartupSeed);
    }

    private static async Task<AuthResponse> DemoLoginAsync(HttpClient client, DemoPersona persona)
    {
        var resp = await client.PostAsJsonAsync(
            "/api/demo/login",
            new DemoLoginRequest(persona),
            DemoTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var auth = await resp.Content.ReadFromJsonAsync<AuthResponse>(DemoTestData.JsonOptions);
        Assert.NotNull(auth);
        return auth;
    }

    private static string ExtractRefreshCookieValue(HttpResponseMessage response)
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var setCookies));
        var match = setCookies.FirstOrDefault(v =>
            v.StartsWith("mwf_rt=", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(match);

        var lower = match.ToLowerInvariant();
        Assert.Contains("httponly", lower);
        Assert.Contains("secure", lower);
        Assert.Contains("samesite=strict", lower);
        Assert.Contains("path=/api/auth", lower);

        var valuePart = match.Split(';')[0];
        var eqIdx = valuePart.IndexOf('=');
        Assert.True(eqIdx >= 0);
        return Uri.UnescapeDataString(valuePart[(eqIdx + 1)..]);
    }

    private static async Task AssertSeededDatasetCountsAsync(AppDbContext db)
    {
        Assert.Equal(3, await db.Providers.CountAsync());
        Assert.Equal(6, await db.Services.CountAsync());
        Assert.Equal(25, await db.Customers.CountAsync());
        Assert.Equal(60, await db.Appointments.CountAsync());

        var blocks = await db.BlockedTimeSlots.ToListAsync();
        Assert.Single(blocks);
        Assert.Null(blocks[0].ProviderId);

        Assert.True(await db.NotificationLogs.AnyAsync(n => n.Status == NotificationStatus.Failed));
        Assert.True(await db.NotificationLogs.AnyAsync(n => n.Status == NotificationStatus.Sent));
    }

    private static void AssertTodayQueueHasAllActiveAndCompletedStatuses(TodayDashboardResponse dashboard)
    {
        Assert.Contains(dashboard.Queue, a => a.Status == AppointmentStatus.Pending);
        Assert.Contains(dashboard.Queue, a => a.Status == AppointmentStatus.Confirmed);
        Assert.Contains(dashboard.Queue, a => a.Status == AppointmentStatus.CheckedIn);
        Assert.Contains(dashboard.Queue, a => a.Status == AppointmentStatus.Completed);
    }

    [Fact]
    public async Task StartupAutoSeed_EmptyDbWithDemoEnabled_SeedsCairoProfile_AndLeavesLastResetNull_AndIsIdempotentOnRestart()
    {
        await using (var factory = CreateDemoFactory(enableDemoStartupSeed: true))
        {
            using var client = DemoTestData.CreateClient(factory);

            var statusResp = await client.GetAsync("/api/demo/status");
            Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
            var status = await statusResp.Content.ReadFromJsonAsync<DemoStatusResponse>(DemoTestData.JsonOptions);
            Assert.NotNull(status);
            Assert.True(status.Enabled);
            Assert.Equal(DemoProfile.Cairo, status.Profile);
            Assert.Null(status.LastResetAtUtc);

            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await AssertSeededDatasetCountsAsync(db);

            var settings = await db.BusinessSettings.SingleAsync(s => s.Id == 1);
            Assert.Equal("Africa/Cairo", settings.TimeZoneId);
            Assert.Equal("EGP", settings.Currency);
            Assert.Equal("ar", settings.DefaultLocale);
            Assert.Equal(12, settings.CancellationCutoffHours);

            var customer = await db.Customers.SingleAsync(c => c.Id == DemoIds.CustomerIds[0]);
            customer.FullName = "Mutated Customer Name";
            await db.SaveChangesAsync();
        }

        await using (var restartedFactory = CreateDemoFactory(enableDemoStartupSeed: true))
        {
            _ = DemoTestData.CreateClient(restartedFactory);
            await using var scope = restartedFactory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var customer = await db.Customers.SingleAsync(c => c.Id == DemoIds.CustomerIds[0]);
            Assert.Equal("Mutated Customer Name", customer.FullName);
        }

        await StaffOpsTestData.ResetDatabaseAsync(fixture);

        await using var missingPasswordFactory = CreateDemoFactory(
            enableDemoStartupSeed: true,
            personaPassword: "");
        Assert.Throws<InvalidOperationException>(() => missingPasswordFactory.CreateClient());
    }

    [Fact]
    public async Task PersonaLogin_IssuesValidJwtAndRefreshCookie_ForAdminReceptionistAndDrSara()
    {
        await using var factory = CreateDemoFactory(enableDemoStartupSeed: true);
        using var client = DemoTestData.CreateClient(factory);

        var cases = new (DemoPersona Persona, string Role, Guid? ProviderId)[]
        {
            (DemoPersona.Admin, StaffRoles.Admin, null),
            (DemoPersona.Receptionist, StaffRoles.Receptionist, null),
            (DemoPersona.DrSara, StaffRoles.Provider, DemoIds.DrSaraProviderId)
        };

        foreach (var (persona, expectedRole, expectedProviderId) in cases)
        {
            var loginResp = await client.PostAsJsonAsync(
                "/api/demo/login",
                new DemoLoginRequest(persona),
                DemoTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);

            var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(DemoTestData.JsonOptions);
            Assert.NotNull(auth);
            Assert.Equal(expectedRole, auth.User.Role);
            Assert.Equal(expectedProviderId, auth.User.ProviderId);

            var refreshCookie = ExtractRefreshCookieValue(loginResp);

            using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
            meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
            var meResp = await client.SendAsync(meReq);
            Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);

            var me = await meResp.Content.ReadFromJsonAsync<AuthUserResponse>(DemoTestData.JsonOptions);
            Assert.NotNull(me);
            Assert.Equal(expectedRole, me.Role);
            Assert.Equal(expectedProviderId, me.ProviderId);

            using var refreshReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
            refreshReq.Headers.Add("Cookie", $"mwf_rt={refreshCookie}");
            refreshReq.Headers.Add("X-Requested-With", "mawidflow");
            var refreshResp = await client.SendAsync(refreshReq);
            Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
            ExtractRefreshCookieValue(refreshResp);
        }

        var directLoginResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest("dr.sara@demo.mawidflow.test", DemoPassword),
            DemoTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, directLoginResp.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var drSaraUser = await db.Users.SingleAsync(u => u.Id == DemoIds.DrSaraUserId);
        Assert.True(drSaraUser.LockoutEnabled);
    }

    [Fact]
    public async Task Reset_RestoresTamperedPersonas_DeletesNonPersonaUsersAndTokens_AndDrSaraJwtSurvivesAcrossProfiles()
    {
        var clock = new AdjustableTimeProvider(DefaultClockUtc);
        await using var factory = CreateDemoFactory(clock: clock, enableDemoStartupSeed: true);
        using var client = DemoTestData.CreateClient(factory);

        var drSaraAuth = await DemoLoginAsync(client, DemoPersona.DrSara);
        var drSaraPreResetJwt = drSaraAuth.AccessToken;

        // Warm settings cache before tampering.
        var initialSettingsResp = await client.GetAsync("/api/public/settings");
        Assert.Equal(HttpStatusCode.OK, initialSettingsResp.StatusCode);

        // Populate idempotency and manage-lookup lockout caches.
        const string idemKey = "demo-reset-idem-key";
        const string lockedRefCode = "MWF-2026-9999";
        using (var scope = factory.Services.CreateScope())
        {
            var idemStore = scope.ServiceProvider.GetRequiredService<IBookingIdempotencyStore>();
            idemStore.Set(idemKey, new CreatePublicBookingResponse(
                "MWF-2026-8888",
                AppointmentStatus.Confirmed,
                DefaultClockUtc.UtcDateTime,
                DefaultClockUtc.UtcDateTime.AddMinutes(30),
                "Test Ar",
                "Test En",
                "Provider Ar",
                "Provider En",
                300m,
                "EGP",
                "Africa/Cairo",
                "https://wa.me/201000000001"));

            for (var i = 0; i < 5; i++)
            {
                var lookupResp = await client.PostAsJsonAsync(
                    "/api/public/bookings/lookup",
                    new LookupPublicBookingRequest(lockedRefCode, "0000"),
                    DemoTestData.JsonOptions);
                Assert.Equal(HttpStatusCode.NotFound, lookupResp.StatusCode);
            }

            var lockedResp = await client.PostAsJsonAsync(
                "/api/public/bookings/lookup",
                new LookupPublicBookingRequest(lockedRefCode, "0000"),
                DemoTestData.JsonOptions);
            await DemoTestData.AssertProblemAsync(lockedResp, HttpStatusCode.TooManyRequests, "rate-limited");
        }

        // Tamper with personas, provider link, non-persona user/token, and BusinessSettings.
        Guid nonPersonaUserId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            // Swap Admin and Receptionist emails/usernames (and normalized columns) to verify collision-safe restore.
            await db.Users
                .Where(u => u.Id == DemoIds.AdminUserId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.UserName, "swap-admin-tmp")
                    .SetProperty(u => u.NormalizedUserName, "SWAP-ADMIN-TMP")
                    .SetProperty(u => u.Email, "swap-admin-tmp@demo.invalid")
                    .SetProperty(u => u.NormalizedEmail, "SWAP-ADMIN-TMP@DEMO.INVALID"));
            await db.Users
                .Where(u => u.Id == DemoIds.ReceptionistUserId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.UserName, "admin@demo.mawidflow.test")
                    .SetProperty(u => u.NormalizedUserName, "ADMIN@DEMO.MAWIDFLOW.TEST")
                    .SetProperty(u => u.Email, "admin@demo.mawidflow.test")
                    .SetProperty(u => u.NormalizedEmail, "ADMIN@DEMO.MAWIDFLOW.TEST"));
            await db.Users
                .Where(u => u.Id == DemoIds.AdminUserId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(u => u.UserName, "reception@demo.mawidflow.test")
                    .SetProperty(u => u.NormalizedUserName, "RECEPTION@DEMO.MAWIDFLOW.TEST")
                    .SetProperty(u => u.Email, "reception@demo.mawidflow.test")
                    .SetProperty(u => u.NormalizedEmail, "RECEPTION@DEMO.MAWIDFLOW.TEST"));

            var admin = await userManager.FindByIdAsync(DemoIds.AdminUserId.ToString());
            Assert.NotNull(admin);
            admin.IsActive = false;
            await userManager.UpdateAsync(admin);

            var receptionist = await userManager.FindByIdAsync(DemoIds.ReceptionistUserId.ToString());
            Assert.NotNull(receptionist);
            receptionist.LockoutEnd = clock.GetUtcNow().AddHours(1);
            receptionist.AccessFailedCount = 5;
            await userManager.UpdateAsync(receptionist);

            var drSara = await userManager.FindByIdAsync(DemoIds.DrSaraUserId.ToString());
            Assert.NotNull(drSara);
            await userManager.RemoveFromRoleAsync(drSara, StaffRoles.Provider);
            await userManager.AddToRoleAsync(drSara, StaffRoles.Admin);

            var drSaraProvider = await db.Providers.SingleAsync(p => p.Id == DemoIds.DrSaraProviderId);
            drSaraProvider.UserId = null;

            nonPersonaUserId = Guid.CreateVersion7();
            var extraUser = new ApplicationUser
            {
                Id = nonPersonaUserId,
                UserName = "rogue@demo.mawidflow.test",
                Email = "rogue@demo.mawidflow.test",
                EmailConfirmed = true,
                FullName = "Rogue Staff",
                IsActive = true,
                LockoutEnabled = true,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime
            };
            var createResult = await userManager.CreateAsync(extraUser, DemoPassword);
            Assert.True(createResult.Succeeded);

            db.RefreshTokens.Add(new RefreshToken
            {
                Id = Guid.CreateVersion7(),
                UserId = nonPersonaUserId,
                FamilyId = Guid.CreateVersion7(),
                TokenHash = RefreshTokenCrypto.Hash("rogue-token-001"),
                ExpiresAtUtc = clock.GetUtcNow().UtcDateTime.AddDays(7),
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime
            });

            var settings = await db.BusinessSettings.SingleAsync(s => s.Id == 1);
            settings.NameEn = "Tampered Clinic";
            settings.CancellationCutoffHours = 99;

            await db.SaveChangesAsync();
        }

        var sw = Stopwatch.StartNew();
        var resetResp = await client.PostAsJsonAsync(
            "/api/demo/reset",
            new DemoResetRequest(DemoProfile.Riyadh),
            DemoTestData.JsonOptions);
        sw.Stop();

        Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"Reset took {sw.Elapsed.TotalSeconds:F2}s");
        var resetDto = await resetResp.Content.ReadFromJsonAsync<DemoResetResponse>(DemoTestData.JsonOptions);
        Assert.NotNull(resetDto);
        Assert.Equal(DemoProfile.Riyadh, resetDto.Profile);

        var statusResp = await client.GetAsync("/api/demo/status");
        Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
        var status = await statusResp.Content.ReadFromJsonAsync<DemoStatusResponse>(DemoTestData.JsonOptions);
        Assert.NotNull(status);
        Assert.Equal(DemoProfile.Riyadh, status.Profile);
        Assert.Equal(resetDto.LastResetAtUtc, status.LastResetAtUtc);

        var publicSettingsResp = await client.GetAsync("/api/public/settings");
        Assert.Equal(HttpStatusCode.OK, publicSettingsResp.StatusCode);
        var publicSettings = await publicSettingsResp.Content.ReadFromJsonAsync<PublicSettingsResponse>(DemoTestData.JsonOptions);
        Assert.NotNull(publicSettings);
        Assert.Equal("Asia/Riyadh", publicSettings.TimeZoneId);
        Assert.Equal("SAR", publicSettings.Currency);
        Assert.Equal(24, publicSettings.CancellationCutoffHours);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var idemStore = scope.ServiceProvider.GetRequiredService<IBookingIdempotencyStore>();
            Assert.False(idemStore.TryGet(idemKey, out _));

            var lookupAfterReset = await client.PostAsJsonAsync(
                "/api/public/bookings/lookup",
                new LookupPublicBookingRequest(lockedRefCode, "0000"),
                DemoTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.NotFound, lookupAfterReset.StatusCode);

            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

            Assert.False(await db.Users.AnyAsync(u => u.Id == nonPersonaUserId));
            Assert.False(await db.RefreshTokens.AnyAsync(r => r.UserId == nonPersonaUserId));

            var expectedPersonas = new (Guid Id, string Email, string Role)[]
            {
                (DemoIds.AdminUserId, "admin@demo.mawidflow.test", StaffRoles.Admin),
                (DemoIds.ReceptionistUserId, "reception@demo.mawidflow.test", StaffRoles.Receptionist),
                (DemoIds.DrSaraUserId, "dr.sara@demo.mawidflow.test", StaffRoles.Provider)
            };

            foreach (var (id, email, expectedRole) in expectedPersonas)
            {
                var user = await userManager.FindByIdAsync(id.ToString());
                Assert.NotNull(user);
                Assert.Equal(email, user.Email);
                Assert.Equal(email, user.UserName);
                Assert.Equal(email.ToUpperInvariant(), user.NormalizedEmail);
                Assert.Equal(email.ToUpperInvariant(), user.NormalizedUserName);
                Assert.True(user.IsActive);
                Assert.Null(user.LockoutEnd);
                Assert.Equal(0, user.AccessFailedCount);
                var roles = await userManager.GetRolesAsync(user);
                Assert.Equal([expectedRole], roles);

                var loginResp = await client.PostAsJsonAsync(
                    "/api/auth/login",
                    new LoginRequest(email, DemoPassword),
                    DemoTestData.JsonOptions);
                Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
            }
        }

        // Dr. Sara's pre-reset JWT still works and returns her Riyadh today queue.
        using var dashReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/dashboard/today");
        dashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", drSaraPreResetJwt);
        var dashResp = await client.SendAsync(dashReq);
        Assert.Equal(HttpStatusCode.OK, dashResp.StatusCode);

        var dashboard = await dashResp.Content.ReadFromJsonAsync<TodayDashboardResponse>(DemoTestData.JsonOptions);
        Assert.NotNull(dashboard);
        Assert.Equal("Asia/Riyadh", dashboard.TimeZoneId);
        AssertTodayQueueHasAllActiveAndCompletedStatuses(dashboard);
    }

    [Fact]
    public async Task Reset_Enforces60sCooldown_AndSerializesConcurrentResets()
    {
        var clock = new AdjustableTimeProvider(DefaultClockUtc);
        await using (var factory = CreateDemoFactory(clock: clock, rateLimitingEnabled: false))
        {
            using var client = DemoTestData.CreateClient(factory);

            var first = await client.PostAsJsonAsync("/api/demo/reset", new DemoResetRequest(DemoProfile.Cairo), DemoTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);

            var second = await client.PostAsJsonAsync("/api/demo/reset", new DemoResetRequest(DemoProfile.Riyadh), DemoTestData.JsonOptions);
            await DemoTestData.AssertProblemAsync(second, HttpStatusCode.TooManyRequests, "rate-limited");
            Assert.True(second.Headers.TryGetValues("Retry-After", out var retryValues));
            Assert.True(int.TryParse(retryValues.Single(), out var retrySeconds) && retrySeconds >= 1);

            clock.Advance(TimeSpan.FromSeconds(60));
            var afterCooldown = await client.PostAsJsonAsync("/api/demo/reset", new DemoResetRequest(DemoProfile.Riyadh), DemoTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.OK, afterCooldown.StatusCode);

            clock.Advance(TimeSpan.FromSeconds(60));
            using var clientA = DemoTestData.CreateClient(factory);
            using var clientB = DemoTestData.CreateClient(factory);
            var concurrent = await Task.WhenAll(
                clientA.PostAsJsonAsync("/api/demo/reset", new DemoResetRequest(DemoProfile.Cairo), DemoTestData.JsonOptions),
                clientB.PostAsJsonAsync("/api/demo/reset", new DemoResetRequest(DemoProfile.Riyadh), DemoTestData.JsonOptions));

            Assert.Equal(1, concurrent.Count(r => r.StatusCode == HttpStatusCode.OK));
            var rejected = Assert.Single(concurrent, r => r.StatusCode == HttpStatusCode.TooManyRequests);
            await DemoTestData.AssertProblemAsync(rejected, HttpStatusCode.TooManyRequests, "rate-limited");
        }

        await using var rateLimitedFactory = CreateDemoFactory(clock: clock, rateLimitingEnabled: true);
        using var rlClient = DemoTestData.CreateClient(rateLimitedFactory);

        var rlFirst = await rlClient.PostAsJsonAsync("/api/demo/reset", new DemoResetRequest(DemoProfile.Cairo), DemoTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, rlFirst.StatusCode);

        var rlSecond = await rlClient.PostAsJsonAsync("/api/demo/reset", new DemoResetRequest(DemoProfile.Riyadh), DemoTestData.JsonOptions);
        await DemoTestData.AssertProblemAsync(rlSecond, HttpStatusCode.TooManyRequests, "rate-limited");
        Assert.True(rlSecond.Headers.TryGetValues("Retry-After", out var rlRetryValues));
        Assert.True(int.TryParse(rlRetryValues.Single(), out var rlRetrySeconds) && rlRetrySeconds >= 1);
    }

    [Fact]
    public async Task InternalCronReset_ValidatesCronKey_AndResetsCurrentProfile()
    {
        var clock = new AdjustableTimeProvider(DefaultClockUtc);
        await using var factory = CreateDemoFactory(clock: clock);
        using var client = DemoTestData.CreateClient(factory);

        var missingKeyResp = await client.PostAsync("/api/internal/demo/reset", content: null);
        await DemoTestData.AssertProblemAsync(missingKeyResp, HttpStatusCode.Unauthorized, "unauthenticated");

        using var wrongKeyReq = new HttpRequestMessage(HttpMethod.Post, "/api/internal/demo/reset");
        wrongKeyReq.Headers.Add("X-MWF-Cron-Key", "wrong-secret");
        var wrongKeyResp = await client.SendAsync(wrongKeyReq);
        await DemoTestData.AssertProblemAsync(wrongKeyResp, HttpStatusCode.Unauthorized, "unauthenticated");

        var riyadhResp = await client.PostAsJsonAsync(
            "/api/demo/reset",
            new DemoResetRequest(DemoProfile.Riyadh),
            DemoTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, riyadhResp.StatusCode);

        // Immediate internal cron reset within 60 s succeeds and preserves Riyadh profile.
        clock.Advance(TimeSpan.FromSeconds(5));
        using var validCronReq = new HttpRequestMessage(HttpMethod.Post, "/api/internal/demo/reset");
        validCronReq.Headers.Add("X-MWF-Cron-Key", CronSecret);
        var validCronResp = await client.SendAsync(validCronReq);
        Assert.Equal(HttpStatusCode.OK, validCronResp.StatusCode);

        var cronDto = await validCronResp.Content.ReadFromJsonAsync<DemoResetResponse>(DemoTestData.JsonOptions);
        Assert.NotNull(cronDto);
        Assert.Equal(DemoProfile.Riyadh, cronDto.Profile);
        Assert.Equal(clock.GetUtcNow().UtcDateTime, cronDto.LastResetAtUtc);

        var settingsResp = await client.GetAsync("/api/public/settings");
        Assert.Equal(HttpStatusCode.OK, settingsResp.StatusCode);
        var settings = await settingsResp.Content.ReadFromJsonAsync<PublicSettingsResponse>(DemoTestData.JsonOptions);
        Assert.NotNull(settings);
        Assert.Equal("Asia/Riyadh", settings.TimeZoneId);
        Assert.Equal("SAR", settings.Currency);
    }

    [Fact]
    public async Task SeededDatabase_EnforcesOverlapConstraint_AndStaysUnder50Mb()
    {
        // Friday 2026-12-18 10:00 UTC.
        var fridayClock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));
        await using var factory = CreateDemoFactory(clock: fridayClock);
        using var client = DemoTestData.CreateClient(factory);

        foreach (var profile in new[] { DemoProfile.Cairo, DemoProfile.Riyadh })
        {
            var resetResp = await client.PostAsJsonAsync(
                "/api/demo/reset",
                new DemoResetRequest(profile),
                DemoTestData.JsonOptions);
            Assert.Equal(HttpStatusCode.OK, resetResp.StatusCode);

            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await AssertSeededDatasetCountsAsync(db);

            var drSaraAuth = await DemoLoginAsync(client, DemoPersona.DrSara);
            using var dashReq = new HttpRequestMessage(HttpMethod.Get, "/api/admin/dashboard/today");
            dashReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", drSaraAuth.AccessToken);
            var dashResp = await client.SendAsync(dashReq);
            Assert.Equal(HttpStatusCode.OK, dashResp.StatusCode);

            var dashboard = await dashResp.Content.ReadFromJsonAsync<TodayDashboardResponse>(DemoTestData.JsonOptions);
            Assert.NotNull(dashboard);
            AssertTodayQueueHasAllActiveAndCompletedStatuses(dashboard);

            fridayClock.Advance(TimeSpan.FromSeconds(60));
        }

        // Verify EX_Appointments_Provider_NoOverlap (23P01) is active against seeded active appointments.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var existingActive = await db.Appointments
                .Where(a => a.ProviderId == DemoIds.DrSaraProviderId &&
                            a.Status != AppointmentStatus.Cancelled &&
                            a.Status != AppointmentStatus.NoShow)
                .FirstAsync();

            var overlapping = new Appointment
            {
                Id = Guid.CreateVersion7(),
                ReferenceCode = "MWF-2026-9991",
                ProviderId = existingActive.ProviderId,
                ServiceId = existingActive.ServiceId,
                CustomerId = existingActive.CustomerId,
                StartUtc = existingActive.StartUtc,
                EndUtc = existingActive.EndUtc,
                BufferEndUtc = existingActive.BufferEndUtc,
                Status = AppointmentStatus.Confirmed,
                PaymentStatus = PaymentStatus.Unpaid,
                PriceSnapshot = existingActive.PriceSnapshot,
                CreatedAtUtc = fridayClock.GetUtcNow().UtcDateTime,
                UpdatedAtUtc = fridayClock.GetUtcNow().UtcDateTime
            };

            db.Appointments.Add(overlapping);
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            var pgEx = Assert.IsType<PostgresException>(ex.InnerException);
            Assert.Equal("23P01", pgEx.SqlState);
        }

        // Verify database size stays under 50 MB (NFR-007).
        await using (var conn = new NpgsqlConnection(fixture.ConnectionString))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT pg_database_size(current_database());";
            var sizeBytes = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            Assert.True(sizeBytes <= 50L * 1024 * 1024, $"Database size {sizeBytes} bytes exceeded 50 MB.");
        }
    }
}
