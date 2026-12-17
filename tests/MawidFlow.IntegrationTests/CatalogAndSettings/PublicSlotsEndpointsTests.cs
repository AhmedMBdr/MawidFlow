using System.Net;
using System.Text.Json;
using MawidFlow.Api.Security;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

[Trait("Category", "CatalogAndSettings")]
public sealed class PublicSlotsEndpointsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    private static readonly DateTimeOffset FixedUtcNow = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero); // 10:00 Africa/Cairo

    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateDbContext();
        await db.Appointments.ExecuteDeleteAsync();
        await db.BlockedTimeSlots.ExecuteDeleteAsync();
        await db.WorkingHours.ExecuteDeleteAsync();
        await db.ProviderServices.ExecuteDeleteAsync();
        await db.Providers.ExecuteDeleteAsync();
        await db.Services.ExecuteDeleteAsync();
        await db.Customers.ExecuteDeleteAsync();

        await db.BusinessSettings
            .Where(s => s.Id == 1)
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.TimeZoneId, "Africa/Cairo"));
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private WebApplicationFactory<Program> CreateFactory(DateTimeOffset? utcNow = null)
    {
        var baseFactory = new MawidFlowWebApplicationFactory(fixture.ConnectionString);
        var time = new FakeTimeProvider(utcNow ?? FixedUtcNow);

        return baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(time);
            }));
    }

    private static async Task SeedWorkingHoursAsync(
        IServiceProvider sp,
        Guid providerId,
        DayOfWeek dayOfWeek,
        params (TimeOnly Start, TimeOnly End)[] shifts)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        foreach (var (start, end) in shifts)
        {
            db.WorkingHours.Add(new WorkingHour
            {
                Id = Guid.CreateVersion7(),
                ProviderId = providerId,
                DayOfWeek = (short)dayOfWeek,
                StartTime = start,
                EndTime = end
            });
        }

        await db.SaveChangesAsync();
    }

    private static async Task SeedBlockedSlotAsync(
        IServiceProvider sp,
        Guid? providerId,
        DateTime startUtc,
        DateTime endUtc,
        string? reason = "Blocked")
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        db.BlockedTimeSlots.Add(new BlockedTimeSlot
        {
            Id = Guid.CreateVersion7(),
            ProviderId = providerId,
            StartUtc = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc),
            EndUtc = DateTime.SpecifyKind(endUtc, DateTimeKind.Utc),
            Reason = reason,
            CreatedAtUtc = FixedUtcNow.UtcDateTime
        });

        await db.SaveChangesAsync();
    }

    private sealed class FakeTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    [Fact]
    public async Task GetPublicSlots_SplitShiftsWithBufferPastShiftEnd_ReturnsExpectedSlotsInBusinessTimeZone()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });

        var service = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10);
        var provider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            serviceIds: [service.Id]);

        // 2026-12-20 is Sunday in Africa/Cairo (UTC+2 winter)
        await SeedWorkingHoursAsync(
            factory.Services,
            provider.Id,
            DayOfWeek.Sunday,
            (new TimeOnly(10, 0), new TimeOnly(14, 0)),
            (new TimeOnly(17, 0), new TimeOnly(21, 0)));

        var resp = await client.GetAsync(
            $"/api/public/slots?serviceId={service.Id}&providerId={provider.Id}&date=2026-12-20");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var raw = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;

        Assert.Equal("2026-12-20", root.GetProperty("date").GetString());
        Assert.Equal("Africa/Cairo", root.GetProperty("timeZoneId").GetString());

        var slots = root.GetProperty("slots").EnumerateArray()
            .Select(s => (
                StartRaw: s.GetProperty("startUtc").GetString()!,
                EndRaw: s.GetProperty("endUtc").GetString()!,
                StartUtc: s.GetProperty("startUtc").GetDateTime().ToUniversalTime(),
                EndUtc: s.GetProperty("endUtc").GetDateTime().ToUniversalTime()))
            .ToArray();

        Assert.NotEmpty(slots);
        Assert.All(slots, s =>
        {
            Assert.EndsWith("Z", s.StartRaw, StringComparison.Ordinal);
            Assert.EndsWith("Z", s.EndRaw, StringComparison.Ordinal);
            Assert.Equal(TimeSpan.FromMinutes(30), s.EndUtc - s.StartUtc);
        });

        // 13:30 local (11:30Z) offered even though 10m buffer extends to 14:10 local
        Assert.Contains(slots, s =>
            s.StartUtc == new DateTime(2026, 12, 20, 11, 30, 0, DateTimeKind.Utc)
            && s.EndUtc == new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc));

        // No slot starts in 13:45–16:45 local (11:45Z–14:45Z)
        var gapStartUtc = new DateTime(2026, 12, 20, 11, 45, 0, DateTimeKind.Utc);
        var gapEndUtc = new DateTime(2026, 12, 20, 14, 45, 0, DateTimeKind.Utc);
        Assert.DoesNotContain(slots, s => s.StartUtc >= gapStartUtc && s.StartUtc <= gapEndUtc);

        // Evening shift: 17:00 local (15:00Z) through 20:30 local (18:30Z)
        Assert.Contains(slots, s => s.StartUtc == new DateTime(2026, 12, 20, 15, 0, 0, DateTimeKind.Utc));
        Assert.Contains(slots, s => s.StartUtc == new DateTime(2026, 12, 20, 18, 30, 0, DateTimeKind.Utc));
        Assert.DoesNotContain(slots, s => s.StartUtc == new DateTime(2026, 12, 20, 18, 45, 0, DateTimeKind.Utc));
    }

    [Fact]
    public async Task GetPublicSlots_ExcludesActiveAppointmentsAndClinicBlocks_IgnoresCancelledAndOtherProviderBlocks()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });

        var service = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10);
        var providerA = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameEn: "Dr. A",
            serviceIds: [service.Id]);
        var providerB = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameEn: "Dr. B",
            serviceIds: [service.Id]);
        var customer = await CatalogTestData.SeedCustomerAsync(factory.Services);

        await SeedWorkingHoursAsync(
            factory.Services,
            providerA.Id,
            DayOfWeek.Sunday,
            (new TimeOnly(10, 0), new TimeOnly(14, 0)));

        // Active appointment 10:00–10:30 local (+10m buffer -> 10:40 local) = 08:00–08:40Z
        await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            providerA.Id,
            service.Id,
            customer.Id,
            new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc),
            durationMinutes: 30,
            bufferMinutes: 10,
            status: AppointmentStatus.Confirmed);

        // Cancelled appointment 11:00–11:30 local = 09:00–09:40Z (must NOT exclude slots)
        var cancelledAppt = await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            providerA.Id,
            service.Id,
            customer.Id,
            new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc),
            durationMinutes: 30,
            bufferMinutes: 10,
            status: AppointmentStatus.Confirmed);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Appointments
                .Where(a => a.Id == cancelledAppt.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Status, AppointmentStatus.Cancelled)
                    .SetProperty(a => a.CancelledAtUtc, FixedUtcNow.UtcDateTime));
        }

        // Clinic-wide block 12:00–13:00 local = 10:00–11:00Z
        await SeedBlockedSlotAsync(
            factory.Services,
            providerId: null,
            new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc),
            "Clinic break");

        // Provider B block 13:00–13:30 local = 11:00–11:30Z (must NOT affect Provider A)
        await SeedBlockedSlotAsync(
            factory.Services,
            providerId: providerB.Id,
            new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 20, 11, 30, 0, DateTimeKind.Utc),
            "Provider B break");

        var resp = await client.GetAsync(
            $"/api/public/slots?serviceId={service.Id}&providerId={providerA.Id}&date=2026-12-20");

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var raw = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        var startTimesUtc = doc.RootElement.GetProperty("slots").EnumerateArray()
            .Select(s => s.GetProperty("startUtc").GetDateTime().ToUniversalTime())
            .ToHashSet();

        // 10:30 local (08:30Z) absent; 10:45 local (08:45Z) present
        Assert.DoesNotContain(new DateTime(2026, 12, 20, 8, 30, 0, DateTimeKind.Utc), startTimesUtc);
        Assert.Contains(new DateTime(2026, 12, 20, 8, 45, 0, DateTimeKind.Utc), startTimesUtc);

        // Cancelled appointment at 11:00 local (09:00Z) does NOT exclude 11:00 or 11:15
        Assert.Contains(new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc), startTimesUtc);
        Assert.Contains(new DateTime(2026, 12, 20, 9, 15, 0, DateTimeKind.Utc), startTimesUtc);

        // Clinic-wide block 12:00–13:00 local (10:00–11:00Z) excludes 12:00–12:45
        Assert.DoesNotContain(new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc), startTimesUtc);
        Assert.DoesNotContain(new DateTime(2026, 12, 20, 10, 15, 0, DateTimeKind.Utc), startTimesUtc);
        Assert.DoesNotContain(new DateTime(2026, 12, 20, 10, 30, 0, DateTimeKind.Utc), startTimesUtc);
        Assert.DoesNotContain(new DateTime(2026, 12, 20, 10, 45, 0, DateTimeKind.Utc), startTimesUtc);

        // 13:00 local (11:00Z) present (Provider B's block ignored)
        Assert.Contains(new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc), startTimesUtc);
    }

    [Fact]
    public async Task GetPublicSlots_OutsideHorizon_Returns422SlotUnavailable()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });

        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);

        // FixedUtcNow is 2026-12-18T08:00Z -> Cairo local date is 2026-12-18
        var yesterdayResp = await client.GetAsync(
            $"/api/public/slots?serviceId={service.Id}&providerId={provider.Id}&date=2026-12-17");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, yesterdayResp.StatusCode);
        await AssertProblemCodeAsync(yesterdayResp, "slot-unavailable");

        // Today + 61 days (2026-12-18 + 61 = 2027-02-17) exceeds PublicHorizonDays = 60
        var beyondHorizonResp = await client.GetAsync(
            $"/api/public/slots?serviceId={service.Id}&providerId={provider.Id}&date=2027-02-17");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, beyondHorizonResp.StatusCode);
        await AssertProblemCodeAsync(beyondHorizonResp, "slot-unavailable");

        // Today + 60 days (2027-02-16) is within horizon
        var maxHorizonResp = await client.GetAsync(
            $"/api/public/slots?serviceId={service.Id}&providerId={provider.Id}&date=2027-02-16");
        Assert.Equal(HttpStatusCode.OK, maxHorizonResp.StatusCode);
    }

    [Fact]
    public async Task GetPublicSlots_InvalidDateUnknownIdsOrMismatch_ReturnsExpectedErrors()
    {
        await using var factory = CreateFactory();
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });

        var activeService = await CatalogTestData.SeedServiceAsync(factory.Services, isActive: true);
        var inactiveService = await CatalogTestData.SeedServiceAsync(factory.Services, isActive: false);
        var activeLinkedProvider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            isActive: true,
            serviceIds: [activeService.Id, inactiveService.Id]);
        var inactiveLinkedProvider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            isActive: false,
            serviceIds: [activeService.Id]);
        var unlinkedProvider = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            isActive: true);

        // Invalid date formats
        foreach (var badDate in new[] { "12/20/2026", string.Empty })
        {
            var resp = await client.GetAsync(
                $"/api/public/slots?serviceId={activeService.Id}&providerId={activeLinkedProvider.Id}&date={Uri.EscapeDataString(badDate)}");
            Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            var raw = await resp.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(raw);
            Assert.Equal("validation-failed", doc.RootElement.GetProperty("code").GetString());
            var dateErrors = doc.RootElement
                .GetProperty("errors")
                .GetProperty("date")
                .EnumerateArray()
                .Select(e => e.GetString())
                .ToArray();
            Assert.Contains("DATE_FORMAT_INVALID", dateErrors);
        }

        // Unknown serviceId -> 404
        var unknownServiceResp = await client.GetAsync(
            $"/api/public/slots?serviceId={Guid.NewGuid()}&providerId={activeLinkedProvider.Id}&date=2026-12-20");
        Assert.Equal(HttpStatusCode.NotFound, unknownServiceResp.StatusCode);
        await AssertProblemCodeAsync(unknownServiceResp, "not-found");

        // Unknown providerId -> 404
        var unknownProviderResp = await client.GetAsync(
            $"/api/public/slots?serviceId={activeService.Id}&providerId={Guid.NewGuid()}&date=2026-12-20");
        Assert.Equal(HttpStatusCode.NotFound, unknownProviderResp.StatusCode);
        await AssertProblemCodeAsync(unknownProviderResp, "not-found");

        // Inactive service -> 422 provider-service-mismatch
        var inactiveServiceResp = await client.GetAsync(
            $"/api/public/slots?serviceId={inactiveService.Id}&providerId={activeLinkedProvider.Id}&date=2026-12-20");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inactiveServiceResp.StatusCode);
        await AssertProblemCodeAsync(inactiveServiceResp, "provider-service-mismatch");

        // Inactive provider -> 422 provider-service-mismatch
        var inactiveProviderResp = await client.GetAsync(
            $"/api/public/slots?serviceId={activeService.Id}&providerId={inactiveLinkedProvider.Id}&date=2026-12-20");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, inactiveProviderResp.StatusCode);
        await AssertProblemCodeAsync(inactiveProviderResp, "provider-service-mismatch");

        // Unlinked active provider & active service -> 422 provider-service-mismatch
        var unlinkedResp = await client.GetAsync(
            $"/api/public/slots?serviceId={activeService.Id}&providerId={unlinkedProvider.Id}&date=2026-12-20");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unlinkedResp.StatusCode);
        await AssertProblemCodeAsync(unlinkedResp, "provider-service-mismatch");
    }

    [Fact]
    public async Task GetPublicSlots_EndpointMetadata_DeclaresAllowAnonymousAndPublicSlotsRateLimit()
    {
        await using var factory = CreateFactory();
        var dataSource = factory.Services.GetRequiredService<EndpointDataSource>();

        var endpoint = dataSource.Endpoints
            .OfType<RouteEndpoint>()
            .SingleOrDefault(e => string.Equals(
                e.RoutePattern.RawText,
                "/api/public/slots",
                StringComparison.OrdinalIgnoreCase));

        Assert.NotNull(endpoint);
        Assert.NotNull(endpoint.Metadata.GetMetadata<IAllowAnonymous>());

        var rateLimit = endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>();
        Assert.NotNull(rateLimit);
        Assert.Equal(RateLimiterConfig.PublicSlots, rateLimit.PolicyName);
    }

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("code").GetString());
        Assert.Equal($"urn:mawidflow:problem:{expectedCode}", doc.RootElement.GetProperty("type").GetString());
    }
}
