using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Enums;
using MawidFlow.IntegrationTests.BookingAndNotifications;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Xunit;

namespace MawidFlow.IntegrationTests.ConcurrencyAndStaffOps;

[Trait("Category", "StaffOps")]
public sealed class DashboardAndAppointmentQueryTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => StaffOpsTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Dashboard_Admin_IncludesRevenueTodayAndTrailing7DayWeek_AndNoShowRate30d_RespectingBusinessTimeZone()
    {
        // 2026-12-20 12:00 Cairo (UTC+2) = 10:00Z.
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 12, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (adminClient, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        // 0-denominator noShowRate30d check on empty database.
        var emptyResp = await adminClient.GetAsync("/api/admin/dashboard/today");
        Assert.Equal(HttpStatusCode.OK, emptyResp.StatusCode);
        var emptyDto = await emptyResp.Content.ReadFromJsonAsync<TodayDashboardResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(emptyDto);
        Assert.Equal("2026-12-20", emptyDto.Date);
        Assert.Equal("Africa/Cairo", emptyDto.TimeZoneId);
        Assert.Equal(0, emptyDto.Kpis.Total);
        Assert.Equal(0m, emptyDto.Kpis.NoShowRate30d);
        Assert.Equal(0m, emptyDto.Kpis.RevenueToday);
        Assert.Equal(0m, emptyDto.Kpis.RevenueWeek);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, durationMinutes: 30, bufferMinutes: 5, price: 200m);
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Cairo Patient");

        // Today just after Cairo local midnight (2026-12-20 00:30 Cairo = 2026-12-19 22:30Z): included in today + week + 30d.
        var todayMidnightAfter = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 0, 30),
            status: AppointmentStatus.Completed, priceSnapshot: 200m);

        // Today Cancelled & NoShow: included in today queue & counts, excluded from revenueToday and revenueWeek.
        var todayCancelled = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 14, 0),
            status: AppointmentStatus.Cancelled, priceSnapshot: 500m);

        var todayNoShow = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 15, 0),
            status: AppointmentStatus.NoShow, priceSnapshot: 600m);

        // Today just before next Cairo midnight (2026-12-20 23:00 Cairo = 21:00Z): included in today + week.
        var todayLate = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 23, 0),
            status: AppointmentStatus.Pending, priceSnapshot: 150m);

        // Tomorrow at Cairo midnight (2026-12-21 00:00 Cairo): excluded from today, week, and 30d.
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 0, 0),
            status: AppointmentStatus.Confirmed, priceSnapshot: 999m);

        // Yesterday just before Cairo midnight (2026-12-19 23:00 Cairo): excluded from today, included in week + 30d.
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 19, 23, 0),
            status: AppointmentStatus.Completed, priceSnapshot: 100m);

        // Day -6 (2026-12-14 00:30 Cairo): included in revenueWeek + 30d.
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 14, 0, 30),
            status: AppointmentStatus.Completed, priceSnapshot: 300m);

        // Day -7 (2026-12-13 23:00 Cairo): excluded from revenueWeek, included in completed30d.
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 13, 23, 0),
            status: AppointmentStatus.Completed, priceSnapshot: 1000m);

        // Day -29 (2026-11-21 00:30 Cairo): included in noShowRate30d.
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 11, 21, 0, 30),
            status: AppointmentStatus.NoShow, priceSnapshot: 400m);

        // Day -30 (2026-11-20 23:00 Cairo): excluded from noShowRate30d.
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 11, 20, 23, 0),
            status: AppointmentStatus.NoShow, priceSnapshot: 700m);

        var resp = await adminClient.GetAsync("/api/admin/dashboard/today");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        var dto = await resp.Content.ReadFromJsonAsync<TodayDashboardResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(dto);
        Assert.Equal("2026-12-20", dto.Date);
        Assert.Equal("Africa/Cairo", dto.TimeZoneId);
        Assert.Equal(
            [todayMidnightAfter.Id, todayCancelled.Id, todayNoShow.Id, todayLate.Id],
            dto.Queue.Select(q => q.Id).ToArray());

        Assert.Equal(4, dto.Kpis.Total);
        Assert.Equal(1, dto.Kpis.ByStatus[nameof(AppointmentStatus.Completed)]);
        Assert.Equal(1, dto.Kpis.ByStatus[nameof(AppointmentStatus.Cancelled)]);
        Assert.Equal(1, dto.Kpis.ByStatus[nameof(AppointmentStatus.NoShow)]);
        Assert.Equal(1, dto.Kpis.ByStatus[nameof(AppointmentStatus.Pending)]);
        Assert.Equal(0, dto.Kpis.ByStatus[nameof(AppointmentStatus.Confirmed)]);
        Assert.Equal(0, dto.Kpis.ByStatus[nameof(AppointmentStatus.CheckedIn)]);

        Assert.Equal(350m, dto.Kpis.RevenueToday); // 200 + 150
        Assert.Equal(750m, dto.Kpis.RevenueWeek);  // 200 + 150 + 100 + 300
        Assert.Equal(0.3333m, dto.Kpis.NoShowRate30d); // 2 / (4 + 2)
    }

    [Fact]
    public async Task Dashboard_Receptionist_OmitsRevenueFields_SeesAllProvidersAndPrices()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 10, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, price: 350m);
        var p1 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. One", serviceIds: [service.Id]);
        var p2 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Two", serviceIds: [service.Id]);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Receptionist Patient", "+201001234567");

        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 11, 0), priceSnapshot: 350m);
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p2.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 12, 0), priceSnapshot: 450m);

        var resp = await client.GetAsync("/api/admin/dashboard/today");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var kpis = doc.RootElement.GetProperty("kpis");
        Assert.Equal(2, kpis.GetProperty("total").GetInt32());
        Assert.False(kpis.TryGetProperty("revenueToday", out _));
        Assert.False(kpis.TryGetProperty("revenueWeek", out _));

        var queue = doc.RootElement.GetProperty("queue");
        Assert.Equal(2, queue.GetArrayLength());
        Assert.Equal(350m, queue[0].GetProperty("priceSnapshot").GetDecimal());
        Assert.Equal(450m, queue[1].GetProperty("priceSnapshot").GetDecimal());
        Assert.Equal("+201001234567", queue[0].GetProperty("customerPhone").GetString());
    }

    [Fact]
    public async Task Dashboard_Provider_SeesOwnQueueOnly_OmitsRevenuePriceEmail_AndMasksPhone()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 10, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (providerClient, providerUser, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(
            factory, StaffRoles.Provider, ProviderLink.Active);

        var ownProviderId = providerUser.ProviderId!.Value;
        var service = await CatalogTestData.SeedServiceAsync(factory.Services, price: 350m);
        await StaffOpsTestData.LinkProviderServicesAsync(factory.Services, ownProviderId, service.Id);
        var otherProvider = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Other", serviceIds: [service.Id]);

        var ownCustomer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Own Patient", "+201001231234", "own@example.com");
        var otherCustomer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Other Patient", "+201009998888", "other@example.com");

        // Own today: 1 Confirmed, 1 NoShow; own yesterday: 1 Completed => own 30d rate = 0.5
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, ownCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 11, 0), status: AppointmentStatus.Confirmed, priceSnapshot: 350m);
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, ownCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 12, 0), status: AppointmentStatus.NoShow, priceSnapshot: 350m);
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, ownCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 19, 12, 0), status: AppointmentStatus.Completed, priceSnapshot: 350m);

        // Other provider appointments should be excluded from both queue and KPIs.
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, otherProvider.Id, service.Id, otherCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 13, 0), status: AppointmentStatus.Completed, priceSnapshot: 900m);

        var resp = await providerClient.GetAsync("/api/admin/dashboard/today");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        var kpis = doc.RootElement.GetProperty("kpis");
        Assert.Equal(2, kpis.GetProperty("total").GetInt32());
        Assert.Equal(0.5m, kpis.GetProperty("noShowRate30d").GetDecimal());
        Assert.False(kpis.TryGetProperty("revenueToday", out _));
        Assert.False(kpis.TryGetProperty("revenueWeek", out _));

        var queue = doc.RootElement.GetProperty("queue");
        Assert.Equal(2, queue.GetArrayLength());
        foreach (var item in queue.EnumerateArray())
        {
            Assert.Equal(ownProviderId, item.GetProperty("providerId").GetGuid());
            Assert.False(item.TryGetProperty("priceSnapshot", out _));
            Assert.Equal("***1234", item.GetProperty("customerPhone").GetString());
        }
    }

    [Fact]
    public async Task ListAppointments_Provider_IgnoresProviderIdQueryParam_AndForeignGetByIdReturns404()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 10, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (providerClient, providerUser, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(
            factory, StaffRoles.Provider, ProviderLink.Active);

        var ownProviderId = providerUser.ProviderId!.Value;
        var service = await CatalogTestData.SeedServiceAsync(factory.Services, price: 350m);
        await StaffOpsTestData.LinkProviderServicesAsync(factory.Services, ownProviderId, service.Id);
        var otherProvider = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Foreign", serviceIds: [service.Id]);

        var ownCustomer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Scoped Patient", "+201001231234", "secret@example.com");
        var otherCustomer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Foreign Patient", "+201009991111", "foreign@example.com");

        var ownAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, ownCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 11, 0), priceSnapshot: 350m);
        var foreignAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, otherProvider.Id, service.Id, otherCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 20, 12, 0), priceSnapshot: 350m);

        var fromIso = Uri.EscapeDataString("2026-12-20T00:00:00Z");
        var toIso = Uri.EscapeDataString("2026-12-21T00:00:00Z");

        var listResp = await providerClient.GetAsync(
            $"/api/admin/appointments?fromUtc={fromIso}&toUtc={toIso}&providerId={otherProvider.Id}");
        Assert.Equal(HttpStatusCode.OK, listResp.StatusCode);

        using (var listDoc = JsonDocument.Parse(await listResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(1, listDoc.RootElement.GetProperty("total").GetInt32());
            var items = listDoc.RootElement.GetProperty("items");
            Assert.Equal(1, items.GetArrayLength());
            Assert.Equal(ownAppt.Id, items[0].GetProperty("id").GetGuid());
            Assert.False(items[0].TryGetProperty("priceSnapshot", out _));
            Assert.Equal("***1234", items[0].GetProperty("customerPhone").GetString());
        }

        // Foreign detail must return 404 not-found (never 403).
        var foreignResp = await providerClient.GetAsync($"/api/admin/appointments/{foreignAppt.Id}");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(foreignResp, HttpStatusCode.NotFound, "not-found")) { }

        // Own detail omits priceSnapshot and customer.email, and masks phone.
        var ownResp = await providerClient.GetAsync($"/api/admin/appointments/{ownAppt.Id}");
        Assert.Equal(HttpStatusCode.OK, ownResp.StatusCode);

        using var ownDoc = JsonDocument.Parse(await ownResp.Content.ReadAsStringAsync());
        Assert.False(ownDoc.RootElement.TryGetProperty("priceSnapshot", out _));
        var customerObj = ownDoc.RootElement.GetProperty("customer");
        Assert.False(customerObj.TryGetProperty("email", out _));
        Assert.Equal("***1234", customerObj.GetProperty("phone").GetString());
    }

    [Fact]
    public async Task ListAppointments_SupportsRangeLimit31Days_Status_Search_AndPagination()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (adminClient, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        var p1 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. One", serviceIds: [service.Id]);
        var p2 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Two", serviceIds: [service.Id]);

        var c1 = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Fatima Zahra", "+201009995678");
        var c2 = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Karim Adel", "+201001112233");

        var a1 = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, c1.Id,
            new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc),
            status: AppointmentStatus.Confirmed, referenceCode: "MWF-2026-9001");
        var a2 = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, c2.Id,
            new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc),
            status: AppointmentStatus.Confirmed, referenceCode: "MWF-2026-9002");
        var a3 = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p2.Id, service.Id, c2.Id,
            new DateTime(2026, 12, 20, 11, 0, 0, DateTimeKind.Utc),
            status: AppointmentStatus.Pending, referenceCode: "MWF-2026-9003");
        var a4 = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, c2.Id,
            new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc),
            status: AppointmentStatus.Confirmed, referenceCode: "MWF-2026-9004");

        var fromUtc = "2026-12-01T00:00:00Z";
        var tooWideToUtc = "2027-01-02T00:00:00Z"; // 32 days -> 400
        var maxToUtc = "2027-01-01T00:00:00Z";     // 31 days -> 200

        var overRangeResp = await adminClient.GetAsync(
            $"/api/admin/appointments?fromUtc={Uri.EscapeDataString(fromUtc)}&toUtc={Uri.EscapeDataString(tooWideToUtc)}");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(overRangeResp, HttpStatusCode.BadRequest, "validation-failed")) { }

        var overPageSizeResp = await adminClient.GetAsync(
            $"/api/admin/appointments?fromUtc={Uri.EscapeDataString(fromUtc)}&toUtc={Uri.EscapeDataString(maxToUtc)}&pageSize=101");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(overPageSizeResp, HttpStatusCode.BadRequest, "validation-failed")) { }

        // Exact 31-day boundary succeeds and paginates page=2, pageSize=2.
        var page2Resp = await adminClient.GetAsync(
            $"/api/admin/appointments?fromUtc={Uri.EscapeDataString(fromUtc)}&toUtc={Uri.EscapeDataString(maxToUtc)}&page=2&pageSize=2");
        Assert.Equal(HttpStatusCode.OK, page2Resp.StatusCode);
        var page2 = await page2Resp.Content.ReadFromJsonAsync<AppointmentListResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(page2);
        Assert.Equal(4, page2.Total);
        Assert.Equal(2, page2.Page);
        Assert.Equal(2, page2.PageSize);
        Assert.Equal([a3.Id, a4.Id], page2.Items.Select(i => i.Id).ToArray());

        // Filter by status=Confirmed & providerId=p1.Id
        var filteredResp = await adminClient.GetAsync(
            $"/api/admin/appointments?fromUtc={Uri.EscapeDataString(fromUtc)}&toUtc={Uri.EscapeDataString(maxToUtc)}&providerId={p1.Id}&status=Confirmed");
        var filtered = await filteredResp.Content.ReadFromJsonAsync<AppointmentListResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(filtered);
        Assert.Equal([a1.Id, a2.Id, a4.Id], filtered.Items.Select(i => i.Id).ToArray());

        // Search by reference code
        var refResp = await adminClient.GetAsync(
            $"/api/admin/appointments?fromUtc={Uri.EscapeDataString(fromUtc)}&toUtc={Uri.EscapeDataString(maxToUtc)}&search=9003");
        var byRef = await refResp.Content.ReadFromJsonAsync<AppointmentListResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(byRef);
        Assert.Equal([a3.Id], byRef.Items.Select(i => i.Id).ToArray());

        // Search by case-insensitive customer name
        var nameResp = await adminClient.GetAsync(
            $"/api/admin/appointments?fromUtc={Uri.EscapeDataString(fromUtc)}&toUtc={Uri.EscapeDataString(maxToUtc)}&search=fAtImA");
        var byName = await nameResp.Content.ReadFromJsonAsync<AppointmentListResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(byName);
        Assert.Equal([a1.Id], byName.Items.Select(i => i.Id).ToArray());

        // Search by phone suffix
        var phoneResp = await adminClient.GetAsync(
            $"/api/admin/appointments?fromUtc={Uri.EscapeDataString(fromUtc)}&toUtc={Uri.EscapeDataString(maxToUtc)}&search=5678");
        var byPhone = await phoneResp.Content.ReadFromJsonAsync<AppointmentListResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(byPhone);
        Assert.Equal([a1.Id], byPhone.Items.Select(i => i.Id).ToArray());
    }
}
