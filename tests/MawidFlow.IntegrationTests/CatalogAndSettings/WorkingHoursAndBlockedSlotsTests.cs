using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Catalog;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

[Trait("Category", "CatalogAndSettings")]
public sealed class WorkingHoursAndBlockedSlotsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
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

    private MawidFlowWebApplicationFactory CreateFactory() => new(fixture.ConnectionString);

    [Fact]
    public async Task WorkingHours_SplitShiftAtomicReplace_AllowsUnchangedStartTimesAndKeepsAppointmentsUntouched()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);
        var customer = await CatalogTestData.SeedCustomerAsync(factory.Services);
        var existingAppt = await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            provider.Id,
            service.Id,
            customer.Id,
            new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc),
            durationMinutes: 30,
            bufferMinutes: 10,
            status: AppointmentStatus.Confirmed);

        // Initial PUT: Sunday 10:00–14:00 & 17:00–21:00
        var initialRequest = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0,
            [
                new WorkingHourIntervalDto("17:00", "21:00"),
                new WorkingHourIntervalDto("10:00", "14:00")
            ])
        ]);

        var putResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{provider.Id}/working-hours",
            initialRequest,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, putResp.StatusCode);

        var getResp = await adminClient.GetAsync($"/api/admin/providers/{provider.Id}/working-hours");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);

        var schedule = await getResp.Content.ReadFromJsonAsync<WorkingHoursResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(schedule);
        Assert.Equal(7, schedule.Days.Count);
        Assert.Equal([0, 1, 2, 3, 4, 5, 6], schedule.Days.Select(d => d.DayOfWeek).ToArray());

        var sunday = schedule.Days[0];
        Assert.Equal(2, sunday.Intervals.Count);
        Assert.Equal(new WorkingHourIntervalDto("10:00", "14:00"), sunday.Intervals[0]);
        Assert.Equal(new WorkingHourIntervalDto("17:00", "21:00"), sunday.Intervals[1]);

        // Re-PUT keeping identical StartTime values (10:00 and 17:00) — must not hit UX_WorkingHours_Provider_Day_Start (23505)
        var updatedRequest = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0,
            [
                new WorkingHourIntervalDto("10:00", "13:00"),
                new WorkingHourIntervalDto("17:00", "20:00")
            ])
        ]);

        var secondPutResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{provider.Id}/working-hours",
            updatedRequest,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, secondPutResp.StatusCode);

        var updatedSchedule = await secondPutResp.Content.ReadFromJsonAsync<WorkingHoursResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(updatedSchedule);
        Assert.Equal(new WorkingHourIntervalDto("10:00", "13:00"), updatedSchedule.Days[0].Intervals[0]);
        Assert.Equal(new WorkingHourIntervalDto("17:00", "20:00"), updatedSchedule.Days[0].Intervals[1]);

        // Existing appointment remains untouched
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var persistedAppt = await db.Appointments.AsNoTracking().SingleOrDefaultAsync(a => a.Id == existingAppt.Id);
        Assert.NotNull(persistedAppt);
        Assert.Equal(AppointmentStatus.Confirmed, persistedAppt.Status);
        Assert.Equal(existingAppt.StartUtc, persistedAppt.StartUtc);
    }

    [Fact]
    public async Task WorkingHours_InvalidOverlap_Returns400ValidationFailedAndLeavesPreviousWeekIntact()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var provider = await CatalogTestData.SeedProviderAsync(factory.Services);

        var validRequest = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0, [new WorkingHourIntervalDto("09:00", "12:00")])
        ]);
        var seedResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{provider.Id}/working-hours",
            validRequest,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, seedResp.StatusCode);

        var overlappingRequest = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0,
            [
                new WorkingHourIntervalDto("10:00", "14:00"),
                new WorkingHourIntervalDto("13:00", "18:00")
            ])
        ]);

        var badResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{provider.Id}/working-hours",
            overlappingRequest,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badResp.StatusCode);

        var raw = await badResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(raw))
        {
            Assert.Equal("validation-failed", doc.RootElement.GetProperty("code").GetString());
            var sundayErrors = doc.RootElement
                .GetProperty("errors")
                .GetProperty("days.sunday")
                .EnumerateArray()
                .Select(e => e.GetString())
                .ToArray();
            Assert.Contains("INTERVALS_OVERLAP", sundayErrors);
        }

        // Previous week remains intact
        var getResp = await adminClient.GetAsync($"/api/admin/providers/{provider.Id}/working-hours");
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
        var persisted = await getResp.Content.ReadFromJsonAsync<WorkingHoursResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(persisted);
        var interval = Assert.Single(persisted.Days[0].Intervals);
        Assert.Equal(new WorkingHourIntervalDto("09:00", "12:00"), interval);
    }

    [Fact]
    public async Task BlockedSlots_ClinicWideAndProviderOverlap_ChecksBufferAndSucceedsOnceCancelled()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, durationMinutes: 30, bufferMinutes: 10);
        var providerA = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. A", serviceIds: [service.Id]);
        var providerB = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. B", serviceIds: [service.Id]);
        var customer = await CatalogTestData.SeedCustomerAsync(factory.Services);

        // 2026-12-20 in Africa/Cairo (UTC+2 winter): 10:00–10:30 local + 10m buffer -> 08:00–08:40 UTC
        var appt = await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            providerA.Id,
            service.Id,
            customer.Id,
            new DateTime(2026, 12, 20, 8, 0, 0, DateTimeKind.Utc),
            durationMinutes: 30,
            bufferMinutes: 10,
            status: AppointmentStatus.Confirmed,
            referenceCode: "MWF-2026-8801");

        // Clinic-wide block 10:35–11:00 local overlaps Provider A's 10:30–10:40 buffer -> 409 block-overlaps-appointments
        var clinicBlockRequest = new CreateBlockedSlotRequest(
            ProviderId: null,
            StartLocal: "2026-12-20T10:35",
            EndLocal: "2026-12-20T11:00",
            Reason: "Clinic power maintenance");

        var conflictResp = await adminClient.PostAsJsonAsync(
            "/api/admin/blocked-slots",
            clinicBlockRequest,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);

        var raw = await conflictResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(raw))
        {
            Assert.Equal("block-overlaps-appointments", doc.RootElement.GetProperty("code").GetString());
            var conflict = Assert.Single(doc.RootElement.GetProperty("conflicts").EnumerateArray());
            Assert.Equal(appt.Id, conflict.GetProperty("appointmentId").GetGuid());
            Assert.Equal("MWF-2026-8801", conflict.GetProperty("referenceCode").GetString());
        }

        // Provider B block at the same time does NOT conflict -> 201 Created
        var providerBResp = await adminClient.PostAsJsonAsync(
            "/api/admin/blocked-slots",
            clinicBlockRequest with { ProviderId = providerB.Id, Reason = "Provider B break" },
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, providerBResp.StatusCode);

        // Cancel Provider A's appointment in DB -> clinic-wide POST now succeeds -> 201 Created
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Appointments
                .Where(a => a.Id == appt.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Status, AppointmentStatus.Cancelled)
                    .SetProperty(a => a.CancelledAtUtc, DateTime.UtcNow));
        }

        var createdResp = await adminClient.PostAsJsonAsync(
            "/api/admin/blocked-slots",
            clinicBlockRequest,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createdResp.StatusCode);

        var created = await createdResp.Content.ReadFromJsonAsync<BlockedSlotResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(created);
        Assert.Equal($"/api/admin/blocked-slots/{created.Id}", createdResp.Headers.Location?.OriginalString);
        Assert.Null(created.ProviderId);
        Assert.Equal(new DateTime(2026, 12, 20, 8, 35, 0, DateTimeKind.Utc), created.StartUtc);
        Assert.Equal(new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc), created.EndUtc);
        Assert.Equal("Clinic power maintenance", created.Reason);
    }

    [Fact]
    public async Task BlockedSlots_DstSpringForwardGapCollapse_Returns400ValidationFailed()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        // 2026-04-24 00:00–01:00 is the Africa/Cairo spring-forward gap; both 00:15 and 00:45 collapse to 01:00 local.
        var dstRequest = new CreateBlockedSlotRequest(
            ProviderId: null,
            StartLocal: "2026-04-24T00:15",
            EndLocal: "2026-04-24T00:45",
            Reason: "DST gap test");

        var resp = await adminClient.PostAsJsonAsync(
            "/api/admin/blocked-slots",
            dstRequest,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);

        var raw = await resp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        Assert.Equal("validation-failed", doc.RootElement.GetProperty("code").GetString());
        var endLocalErrors = doc.RootElement
            .GetProperty("errors")
            .GetProperty("endLocal")
            .EnumerateArray()
            .Select(e => e.GetString())
            .ToArray();
        Assert.Contains("END_BEFORE_START", endLocalErrors);
    }

    [Fact]
    public async Task BlockedSlots_ListWithRangeAndProviderFilter_AndDeleteIdempotency()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var provider = await CatalogTestData.SeedProviderAsync(factory.Services);

        var clinicResp = await adminClient.PostAsJsonAsync(
            "/api/admin/blocked-slots",
            new CreateBlockedSlotRequest(null, "2026-12-21T10:00", "2026-12-21T11:00", "Clinic"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, clinicResp.StatusCode);
        var clinicSlot = await clinicResp.Content.ReadFromJsonAsync<BlockedSlotResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(clinicSlot);

        var providerResp = await adminClient.PostAsJsonAsync(
            "/api/admin/blocked-slots",
            new CreateBlockedSlotRequest(provider.Id, "2026-12-21T12:00", "2026-12-21T13:00", "Provider"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, providerResp.StatusCode);
        var providerSlot = await providerResp.Content.ReadFromJsonAsync<BlockedSlotResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(providerSlot);

        // List all intersecting 2026-12-21 UTC
        var listAllResp = await adminClient.GetAsync(
            "/api/admin/blocked-slots?fromUtc=2026-12-21T00:00:00Z&toUtc=2026-12-22T00:00:00Z");
        Assert.Equal(HttpStatusCode.OK, listAllResp.StatusCode);
        var allSlots = await listAllResp.Content.ReadFromJsonAsync<List<BlockedSlotResponse>>(CatalogTestData.JsonOptions);
        Assert.NotNull(allSlots);
        Assert.Equal(2, allSlots.Count);
        Assert.Equal(clinicSlot.Id, allSlots[0].Id);
        Assert.Equal(providerSlot.Id, allSlots[1].Id);

        // Filter by providerId narrows to provider's block only
        var filteredResp = await adminClient.GetAsync(
            $"/api/admin/blocked-slots?fromUtc=2026-12-21T00:00:00Z&toUtc=2026-12-22T00:00:00Z&providerId={provider.Id}");
        Assert.Equal(HttpStatusCode.OK, filteredResp.StatusCode);
        var filtered = await filteredResp.Content.ReadFromJsonAsync<List<BlockedSlotResponse>>(CatalogTestData.JsonOptions);
        Assert.NotNull(filtered);
        var single = Assert.Single(filtered);
        Assert.Equal(providerSlot.Id, single.Id);

        // Invalid range (toUtc <= fromUtc) -> 400 validation-failed
        var badRangeResp = await adminClient.GetAsync(
            "/api/admin/blocked-slots?fromUtc=2026-12-22T00:00:00Z&toUtc=2026-12-21T00:00:00Z");
        Assert.Equal(HttpStatusCode.BadRequest, badRangeResp.StatusCode);

        // DELETE returns 204, second DELETE returns 404
        var firstDelete = await adminClient.DeleteAsync($"/api/admin/blocked-slots/{providerSlot.Id}");
        Assert.Equal(HttpStatusCode.NoContent, firstDelete.StatusCode);

        var secondDelete = await adminClient.DeleteAsync($"/api/admin/blocked-slots/{providerSlot.Id}");
        Assert.Equal(HttpStatusCode.NotFound, secondDelete.StatusCode);
    }

    [Fact]
    public async Task WorkingHoursAndBlockedSlots_EnforceFr023RbacPolicies()
    {
        await using var factory = CreateFactory();
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services);

        var validHours = new UpdateWorkingHoursRequest(
        [
            new WorkingHourDayDto(0, [new WorkingHourIntervalDto("09:00", "12:00")])
        ]);
        var validBlock = new CreateBlockedSlotRequest(null, "2026-12-22T10:00", "2026-12-22T11:00", "RBAC");

        // Unauthenticated -> 401
        using var anonClient = CatalogTestData.CreateClient(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync($"/api/admin/providers/{provider.Id}/working-hours")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}/working-hours", validHours, CatalogTestData.JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/admin/blocked-slots?fromUtc=2026-12-22T00:00:00Z&toUtc=2026-12-23T00:00:00Z")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.PostAsJsonAsync("/api/admin/blocked-slots", validBlock, CatalogTestData.JsonOptions)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.DeleteAsync($"/api/admin/blocked-slots/{Guid.NewGuid()}")).StatusCode);

        // Receptionist -> GET 200 (StaffDesk), PUT/POST/DELETE 403 (AdminOnly)
        var (receptionistClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        using (receptionistClient)
        {
            Assert.Equal(HttpStatusCode.OK, (await receptionistClient.GetAsync($"/api/admin/providers/{provider.Id}/working-hours")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await receptionistClient.GetAsync("/api/admin/blocked-slots?fromUtc=2026-12-22T00:00:00Z&toUtc=2026-12-23T00:00:00Z")).StatusCode);

            Assert.Equal(HttpStatusCode.Forbidden, (await receptionistClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}/working-hours", validHours, CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await receptionistClient.PostAsJsonAsync("/api/admin/blocked-slots", validBlock, CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await receptionistClient.DeleteAsync($"/api/admin/blocked-slots/{Guid.NewGuid()}")).StatusCode);
        }

        // Provider -> 403 on all endpoints
        var (providerClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(
            factory,
            StaffRoles.Provider,
            link: ProviderLink.Active);
        using (providerClient)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.GetAsync($"/api/admin/providers/{provider.Id}/working-hours")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}/working-hours", validHours, CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.GetAsync("/api/admin/blocked-slots?fromUtc=2026-12-22T00:00:00Z&toUtc=2026-12-23T00:00:00Z")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.PostAsJsonAsync("/api/admin/blocked-slots", validBlock, CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.DeleteAsync($"/api/admin/blocked-slots/{Guid.NewGuid()}")).StatusCode);
        }
    }
}
