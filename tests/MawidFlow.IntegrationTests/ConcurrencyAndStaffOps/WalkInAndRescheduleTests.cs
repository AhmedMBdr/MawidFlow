using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Enums;
using MawidFlow.IntegrationTests.BookingAndNotifications;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MawidFlow.IntegrationTests.ConcurrencyAndStaffOps;

[Trait("Category", "StaffOps")]
public sealed class WalkInAndRescheduleTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => StaffOpsTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task AdminSlots_StaffRules_SupportsWalkInBackdate_AndExcludeAppointmentId_IncludingDeactivatedService()
    {
        // Monday 2026-12-21 10:10 Cairo = 08:10Z.
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 10), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(
            factory.Services,
            durationMinutes: 30,
            bufferMinutes: 10,
            shifts:
            [
                (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)),
                (DayOfWeek.Wednesday, new TimeOnly(9, 0), new TimeOnly(17, 0))
            ]);

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var slot1100Utc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0);
        var existingAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            slot1100Utc, durationMinutes: 30, bufferMinutes: 10);

        var slot1000Utc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0); // 10m in past -> allowed
        var slot0945Utc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 45); // 25m in past -> excluded

        var slotsResp = await client.GetAsync(
            $"/api/admin/slots?serviceId={schedule.Service.Id}&providerId={schedule.Provider.Id}&date=2026-12-21");
        Assert.Equal(HttpStatusCode.OK, slotsResp.StatusCode);
        var slotsDto = await slotsResp.Content.ReadFromJsonAsync<PublicSlotsResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(slotsDto);
        Assert.Contains(slotsDto.Slots, s => s.StartUtc == slot1000Utc);
        Assert.DoesNotContain(slotsDto.Slots, s => s.StartUtc == slot0945Utc);
        Assert.DoesNotContain(slotsDto.Slots, s => s.StartUtc == slot1100Utc);

        // Staff horizon extends to 365 days (> 60-day public horizon). 2027-03-31 is Wednesday (100 days out).
        var farResp = await client.GetAsync(
            $"/api/admin/slots?serviceId={schedule.Service.Id}&providerId={schedule.Provider.Id}&date=2027-03-31");
        Assert.Equal(HttpStatusCode.OK, farResp.StatusCode);
        var farDto = await farResp.Content.ReadFromJsonAsync<PublicSlotsResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(farDto);
        Assert.NotEmpty(farDto.Slots);

        // excludeAppointmentId frees the appointment's own slot.
        var excludedResp = await client.GetAsync(
            $"/api/admin/slots?serviceId={schedule.Service.Id}&providerId={schedule.Provider.Id}&date=2026-12-21&excludeAppointmentId={existingAppt.Id}");
        Assert.Equal(HttpStatusCode.OK, excludedResp.StatusCode);
        var excludedDto = await excludedResp.Content.ReadFromJsonAsync<PublicSlotsResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(excludedDto);
        Assert.Contains(excludedDto.Slots, s => s.StartUtc == slot1100Utc);

        // Deactivate service: normal slot lookup returns 422, reschedule lookup with excludeAppointmentId still succeeds.
        await using (var db = fixture.CreateDbContext())
        {
            await db.Services
                .Where(s => s.Id == schedule.Service.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        }

        var inactiveNormalResp = await client.GetAsync(
            $"/api/admin/slots?serviceId={schedule.Service.Id}&providerId={schedule.Provider.Id}&date=2026-12-21");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(inactiveNormalResp, HttpStatusCode.UnprocessableEntity, "provider-service-mismatch")) { }

        var inactiveExcludeResp = await client.GetAsync(
            $"/api/admin/slots?serviceId={schedule.Service.Id}&providerId={schedule.Provider.Id}&date=2026-12-21&excludeAppointmentId={existingAppt.Id}");
        Assert.Equal(HttpStatusCode.OK, inactiveExcludeResp.StatusCode);
        var inactiveExcludeDto = await inactiveExcludeResp.Content.ReadFromJsonAsync<PublicSlotsResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(inactiveExcludeDto);
        Assert.Contains(inactiveExcludeDto.Slots, s => s.StartUtc == slot1100Utc);
    }

    [Fact]
    public async Task WalkIn_ValidBackdate10Min_CreatesConfirmedWithCreatedByUserId_AndBookingConfirmedNotification()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 10), TimeSpan.Zero));
        var emailSender = new StubEmailSender();
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock, emailSender: emailSender);
        var (client, receptionistUser, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services, durationMinutes: 30, bufferMinutes: 10, price: 450m);
        var backdatedStartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);

        var resp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                backdatedStartUtc,
                CustomerId: null,
                new WalkInCustomerInput("WalkIn Patient", "+20", "01001234567", "walkin@example.com", "en")),
            StaffOpsTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        var created = await resp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(created);
        Assert.Equal($"/api/admin/appointments/{created.Id}", resp.Headers.Location?.ToString());
        Assert.Equal(AppointmentStatus.Confirmed, created.Status);
        Assert.Equal(450m, created.PriceSnapshot);
        Assert.Equal(backdatedStartUtc, created.StartUtc);
        Assert.Equal(backdatedStartUtc.AddMinutes(30), created.EndUtc);
        Assert.Equal(backdatedStartUtc.AddMinutes(40), created.BufferEndUtc);

        await emailSender.WaitForCallsAsync(1);
        var emailLog = await StaffOpsTestData.WaitForEmailLogAsync(
            fixture,
            l => l.AppointmentId == created.Id
                 && l.Channel == NotificationChannel.Email
                 && l.Status == NotificationStatus.Sent);

        Assert.Equal(NotificationTemplateKey.BookingConfirmed, emailLog.TemplateKey);
        Assert.Equal("walkin@example.com", emailLog.Recipient);

        await using var db = fixture.CreateDbContext();
        var appt = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == created.Id);
        Assert.Equal(receptionistUser.Id, appt.CreatedByUserId);

        var waLog = await db.NotificationLogs.AsNoTracking()
            .SingleAsync(n => n.AppointmentId == created.Id && n.Channel == NotificationChannel.WhatsAppLink);
        Assert.Equal(NotificationTemplateKey.BookingConfirmed, waLog.TemplateKey);
        Assert.Equal(NotificationStatus.Generated, waLog.Status);
    }

    [Fact]
    public async Task WalkIn_Backdate30Min_Returns422SlotUnavailable()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 30), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var tooOldStartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);

        var resp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                tooOldStartUtc,
                CustomerId: null,
                new WalkInCustomerInput("Late WalkIn", "+20", "01001234568", null, "ar")),
            StaffOpsTestData.JsonOptions);

        using (await StaffOpsTestData.AssertProblemDetailsAsync(resp, HttpStatusCode.UnprocessableEntity, "slot-unavailable")) { }
    }

    [Fact]
    public async Task WalkIn_ExistingCustomerById_AndUpsertByPhoneWithoutOverwritingFullName_AndXorValidation400()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Original Name", "+201001112233", email: null, preferredLocale: "ar");

        var slot1 = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        var slot2 = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0);

        // Both customerId and customer provided -> 400
        var bothResp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                slot1,
                CustomerId: customer.Id,
                Customer: new WalkInCustomerInput("Other Name", "+20", "01001112233", null, "ar")),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(bothResp, HttpStatusCode.BadRequest, "validation-failed")) { }

        // Neither customerId nor customer provided -> 400
        var neitherResp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(schedule.Service.Id, schedule.Provider.Id, slot1, null, null),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(neitherResp, HttpStatusCode.BadRequest, "validation-failed")) { }

        // Existing CustomerId -> links without duplicating customer.
        var byIdResp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(schedule.Service.Id, schedule.Provider.Id, slot1, customer.Id, null),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, byIdResp.StatusCode);
        var byIdDto = await byIdResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(byIdDto);
        Assert.Equal(customer.Id, byIdDto.Customer.Id);
        Assert.Equal("Original Name", byIdDto.Customer.FullName);

        // Upsert by phone preserves FullName and backfills null Email.
        var byPhoneResp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                slot2,
                CustomerId: null,
                Customer: new WalkInCustomerInput("WalkIn Attempted Rename", "+20", "01001112233", "backfill@example.com", "en")),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, byPhoneResp.StatusCode);
        var byPhoneDto = await byPhoneResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(byPhoneDto);
        Assert.Equal(customer.Id, byPhoneDto.Customer.Id);
        Assert.Equal("Original Name", byPhoneDto.Customer.FullName);
        Assert.Equal("backfill@example.com", byPhoneDto.Customer.Email);

        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Customers.CountAsync());
        var dbCustomer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id);
        Assert.Equal("Original Name", dbCustomer.FullName);
        Assert.Equal("backfill@example.com", dbCustomer.Email);
        Assert.Equal("en", dbCustomer.PreferredLocale);
    }

    [Fact]
    public async Task WalkIn_ActiveOverlap_Returns409SlotConflictWithOrderedAlternatives_AndLeavesZeroOrphanRows()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, durationMinutes: 30, bufferMinutes: 10);
        var p1 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Primary", displayOrder: 0, serviceIds: [service.Id]);
        var p2 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Backup", displayOrder: 1, serviceIds: [service.Id]);

        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p1.Id, (DayOfWeek.Monday, new TimeOnly(9, 45), new TimeOnly(11, 30)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p2.Id, (DayOfWeek.Monday, new TimeOnly(9, 45), new TimeOnly(11, 30)));

        var existingCustomer = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Existing Patient");
        var targetSlotUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, existingCustomer.Id,
            targetSlotUtc, durationMinutes: 30, bufferMinutes: 10);

        var conflictResp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                service.Id,
                p1.Id,
                targetSlotUtc,
                CustomerId: null,
                new WalkInCustomerInput("Should Rollback", "+20", "01007778899", "orphan@example.com", "ar")),
            StaffOpsTestData.JsonOptions);

        using var doc = await StaffOpsTestData.AssertProblemDetailsAsync(conflictResp, HttpStatusCode.Conflict, "slot-conflict");
        var alternatives = JsonSerializer.Deserialize<SlotAlternative[]>(
            doc.RootElement.GetProperty("alternatives").GetRawText(),
            StaffOpsTestData.JsonOptions);
        Assert.NotNull(alternatives);
        Assert.Equal(3, alternatives.Length);

        // Same-provider alternatives ordered by proximity first, then other active linked provider at exact requested time.
        Assert.Equal(p1.Id, alternatives[0].ProviderId);
        Assert.Equal(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 45), alternatives[0].StartUtc);
        Assert.Equal(p1.Id, alternatives[1].ProviderId);
        Assert.Equal(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0), alternatives[1].StartUtc);
        Assert.Equal(p2.Id, alternatives[2].ProviderId);
        Assert.Equal(targetSlotUtc, alternatives[2].StartUtc);

        await using var db = fixture.CreateDbContext();
        Assert.False(await db.Customers.AnyAsync(c => c.PhoneNormalized == "+201007778899"));
        Assert.Equal(1, await db.Appointments.CountAsync());
        Assert.Equal(0, await db.NotificationLogs.CountAsync());
    }

    [Fact]
    public async Task Reschedule_SameProviderOverlappingOwnOldSlot_AndDeactivatedService_Returns200_RecomputesDurationBuffer_AndLogsBookingRescheduled()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        var emailSender = new StubEmailSender();
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock, emailSender: emailSender);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(
            factory.Services, durationMinutes: 60, bufferMinutes: 0, price: 350m);
        var customer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Resched Patient", "+201005551122", "resched@example.com", "en");

        var oldStartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            oldStartUtc, durationMinutes: 60, bufferMinutes: 0, priceSnapshot: 350m);

        // Deactivate service and change duration/buffer/price before rescheduling.
        await using (var db = fixture.CreateDbContext())
        {
            await db.Services
                .Where(s => s.Id == schedule.Service.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.IsActive, false)
                    .SetProperty(x => x.DurationMinutes, 30)
                    .SetProperty(x => x.BufferMinutes, 15)
                    .SetProperty(x => x.Price, 999m));
        }

        // 10:15 Cairo overlaps old 10:00–11:00 slot on the same provider.
        var newStartUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 15);
        var resp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/schedule",
            new RescheduleAppointmentRequest(newStartUtc, schedule.Provider.Id, appt.RowVersion),
            StaffOpsTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var updated = await resp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal(newStartUtc, updated.StartUtc);
        Assert.Equal(newStartUtc.AddMinutes(30), updated.EndUtc);
        Assert.Equal(newStartUtc.AddMinutes(45), updated.BufferEndUtc);
        Assert.Equal(350m, updated.PriceSnapshot); // Preserved snapshot, not 999m.
        Assert.NotEqual(appt.RowVersion, updated.RowVersion);

        await emailSender.WaitForCallsAsync(1);
        var emailLog = await StaffOpsTestData.WaitForEmailLogAsync(
            fixture,
            l => l.AppointmentId == appt.Id
                 && l.Channel == NotificationChannel.Email
                 && l.Status == NotificationStatus.Sent);
        Assert.Equal(NotificationTemplateKey.BookingRescheduled, emailLog.TemplateKey);

        await using var verifyDb = fixture.CreateDbContext();
        var waLog = await verifyDb.NotificationLogs.AsNoTracking()
            .SingleAsync(n => n.AppointmentId == appt.Id && n.Channel == NotificationChannel.WhatsAppLink);
        Assert.Equal(NotificationTemplateKey.BookingRescheduled, waLog.TemplateKey);
    }

    [Fact]
    public async Task Reschedule_DifferentActiveLinkedProvider_Returns200()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, durationMinutes: 30, bufferMinutes: 10);
        var p1 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. A", serviceIds: [service.Id]);
        var p2 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. B", serviceIds: [service.Id]);
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p1.Id, (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p2.Id, (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var slotUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, customer.Id, slotUtc);

        var newSlotUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 12, 0);
        var resp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/schedule",
            new RescheduleAppointmentRequest(newSlotUtc, p2.Id, appt.RowVersion),
            StaffOpsTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var updated = await resp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal(p2.Id, updated.Provider.Id);
        Assert.Equal(newSlotUtc, updated.StartUtc);
    }

    [Fact]
    public async Task Reschedule_InactiveOrUnlinkedProvider_Returns422ProviderServiceMismatch()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        var activeLinked = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);
        var inactiveLinked = await CatalogTestData.SeedProviderAsync(factory.Services, isActive: false, serviceIds: [service.Id]);
        var activeUnlinked = await CatalogTestData.SeedProviderAsync(factory.Services, isActive: true, serviceIds: []);

        await BookingTestData.SeedWorkingHoursAsync(factory.Services, activeLinked.Id, (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, inactiveLinked.Id, (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, activeUnlinked.Id, (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, activeLinked.Id, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0));

        var targetUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0);

        var inactiveResp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/schedule",
            new RescheduleAppointmentRequest(targetUtc, inactiveLinked.Id, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(inactiveResp, HttpStatusCode.UnprocessableEntity, "provider-service-mismatch")) { }

        var unlinkedResp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/schedule",
            new RescheduleAppointmentRequest(targetUtc, activeUnlinked.Id, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(unlinkedResp, HttpStatusCode.UnprocessableEntity, "provider-service-mismatch")) { }
    }

    [Fact]
    public async Task Reschedule_CheckedIn_Returns409InvalidTransition()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0),
            status: AppointmentStatus.CheckedIn);

        var resp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/schedule",
            new RescheduleAppointmentRequest(
                StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0),
                schedule.Provider.Id,
                appt.RowVersion),
            StaffOpsTestData.JsonOptions);

        using (await StaffOpsTestData.AssertProblemDetailsAsync(resp, HttpStatusCode.Conflict, "invalid-transition")) { }
    }

    [Fact]
    public async Task Reschedule_StaleRowVersion_Returns409ConcurrencyConflict()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0));

        // Bump RowVersion (xmin) via another valid mutation first.
        var bumpResp = await client.PatchAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/notes",
            new UpdateAppointmentNotesRequest("Concurrent edit", appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, bumpResp.StatusCode);

        var staleResp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/schedule",
            new RescheduleAppointmentRequest(
                StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0),
                schedule.Provider.Id,
                appt.RowVersion),
            StaffOpsTestData.JsonOptions);

        using (await StaffOpsTestData.AssertProblemDetailsAsync(staleResp, HttpStatusCode.Conflict, "concurrency-conflict")) { }
    }

    [Fact]
    public async Task Reschedule_OverlapWithAnotherAppointment_Returns409SlotConflict_WithAlternatives_AndOriginalRowUnchanged()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, durationMinutes: 30, bufferMinutes: 10);
        var p1 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. One", displayOrder: 0, serviceIds: [service.Id]);
        var p2 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Two", displayOrder: 1, serviceIds: [service.Id]);

        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p1.Id, (DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(12, 15)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p2.Id, (DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(12, 15)));

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var slot1000Utc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        var slot1100Utc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0);

        var appt1 = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, customer.Id, slot1000Utc, durationMinutes: 30, bufferMinutes: 10);
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, customer.Id, slot1100Utc, durationMinutes: 30, bufferMinutes: 10);

        var resp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt1.Id}/schedule",
            new RescheduleAppointmentRequest(slot1100Utc, p1.Id, appt1.RowVersion),
            StaffOpsTestData.JsonOptions);

        using var doc = await StaffOpsTestData.AssertProblemDetailsAsync(resp, HttpStatusCode.Conflict, "slot-conflict");
        var alternatives = JsonSerializer.Deserialize<SlotAlternative[]>(
            doc.RootElement.GetProperty("alternatives").GetRawText(),
            StaffOpsTestData.JsonOptions);
        Assert.NotNull(alternatives);
        Assert.NotEmpty(alternatives);
        Assert.Contains(alternatives, a => a.ProviderId == p2.Id && a.StartUtc == slot1100Utc);

        await using var db = fixture.CreateDbContext();
        var unchanged = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == appt1.Id);
        Assert.Equal(slot1000Utc, unchanged.StartUtc);
        Assert.Equal(p1.Id, unchanged.ProviderId);
        Assert.Equal(appt1.RowVersion, unchanged.RowVersion);
        Assert.Equal(0, await db.NotificationLogs.CountAsync());
    }

    [Fact]
    public async Task Reschedule_DeactivatedServiceConflict_Returns409SlotConflict_WithOrderedAlternatives()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var adminAuth = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var client = adminAuth.Client;

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, durationMinutes: 30, bufferMinutes: 10);
        var p1 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. One", displayOrder: 0, serviceIds: [service.Id]);
        var p2 = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Two", displayOrder: 1, serviceIds: [service.Id]);
        var inactiveLinked = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Inactive", isActive: false, displayOrder: 2, serviceIds: [service.Id]);
        var activeUnlinked = await CatalogTestData.SeedProviderAsync(factory.Services, nameEn: "Dr. Unlinked", isActive: true, displayOrder: 3, serviceIds: []);

        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p1.Id, (DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(12, 15)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, p2.Id, (DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(12, 15)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, inactiveLinked.Id, (DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(12, 15)));
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, activeUnlinked.Id, (DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(12, 15)));

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var slot1000Utc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        var slot1100Utc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0);

        var appt1 = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, customer.Id, slot1000Utc, durationMinutes: 30, bufferMinutes: 10);
        await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, p1.Id, service.Id, customer.Id, slot1100Utc, durationMinutes: 30, bufferMinutes: 10);

        await using (var setupDb = fixture.CreateDbContext())
        {
            await setupDb.Services
                .Where(s => s.Id == service.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.IsActive, false));
        }

        var resp = await client.PutAsJsonAsync(
            $"/api/admin/appointments/{appt1.Id}/schedule",
            new RescheduleAppointmentRequest(slot1100Utc, p1.Id, appt1.RowVersion),
            StaffOpsTestData.JsonOptions);

        using var doc = await StaffOpsTestData.AssertProblemDetailsAsync(resp, HttpStatusCode.Conflict, "slot-conflict");
        var alternatives = JsonSerializer.Deserialize<SlotAlternative[]>(
            doc.RootElement.GetProperty("alternatives").GetRawText(),
            StaffOpsTestData.JsonOptions);
        Assert.NotNull(alternatives);
        Assert.Equal(4, alternatives.Length);

        Assert.Equal(p1.Id, alternatives[0].ProviderId);
        Assert.Equal(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 15), alternatives[0].StartUtc);
        Assert.Equal(p1.Id, alternatives[1].ProviderId);
        Assert.Equal(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 45), alternatives[1].StartUtc);
        Assert.Equal(p1.Id, alternatives[2].ProviderId);
        Assert.Equal(slot1000Utc, alternatives[2].StartUtc);
        Assert.Equal(p2.Id, alternatives[3].ProviderId);
        Assert.Equal(slot1100Utc, alternatives[3].StartUtc);

        await using var db = fixture.CreateDbContext();
        var unchanged = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == appt1.Id);
        Assert.Equal(slot1000Utc, unchanged.StartUtc);
        Assert.Equal(p1.Id, unchanged.ProviderId);
        Assert.Equal(appt1.RowVersion, unchanged.RowVersion);
    }

    [Fact]
    public async Task WalkIn_Reschedule_AdminSlots_AsProvider_Returns403Forbidden()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (providerClient, providerUser, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(
            factory, StaffRoles.Provider, ProviderLink.Active);

        var providerId = providerUser.ProviderId!.Value;
        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        await StaffOpsTestData.LinkProviderServicesAsync(factory.Services, providerId, service.Id);
        await BookingTestData.SeedWorkingHoursAsync(factory.Services, providerId, (DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(17, 0)));

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, providerId, service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0));

        var slotsResp = await providerClient.GetAsync(
            $"/api/admin/slots?serviceId={service.Id}&providerId={providerId}&date=2026-12-21");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(slotsResp, HttpStatusCode.Forbidden, "forbidden")) { }

        var walkInResp = await providerClient.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                service.Id,
                providerId,
                StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0),
                customer.Id,
                null),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(walkInResp, HttpStatusCode.Forbidden, "forbidden")) { }

        var reschedResp = await providerClient.PutAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/schedule",
            new RescheduleAppointmentRequest(
                StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 12, 0),
                providerId,
                appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(reschedResp, HttpStatusCode.Forbidden, "forbidden")) { }
    }
}
