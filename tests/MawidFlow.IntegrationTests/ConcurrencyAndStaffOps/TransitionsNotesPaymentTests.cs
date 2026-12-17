using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MawidFlow.Application.Appointments;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Enums;
using MawidFlow.IntegrationTests.BookingAndNotifications;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MawidFlow.IntegrationTests.ConcurrencyAndStaffOps;

[Trait("Category", "StaffOps")]
public sealed class TransitionsNotesPaymentTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => StaffOpsTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Transition_PendingToConfirmed_LogsBookingConfirmed_AndEnqueuesEmail()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        var emailSender = new StubEmailSender();
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock, emailSender: emailSender);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Confirm Patient", "+201002223344", "confirm@example.com", "ar");

        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0),
            status: AppointmentStatus.Pending);

        var resp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Confirmed, null, appt.RowVersion),
            StaffOpsTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var updated = await resp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal(AppointmentStatus.Confirmed, updated.Status);
        Assert.NotEqual(appt.RowVersion, updated.RowVersion);

        await emailSender.WaitForCallsAsync(1);
        var emailLog = await StaffOpsTestData.WaitForEmailLogAsync(
            fixture,
            l => l.AppointmentId == appt.Id
                 && l.Channel == NotificationChannel.Email
                 && l.Status == NotificationStatus.Sent);
        Assert.Equal(NotificationTemplateKey.BookingConfirmed, emailLog.TemplateKey);
        Assert.Equal("confirm@example.com", emailLog.Recipient);

        await using var db = fixture.CreateDbContext();
        var waLog = await db.NotificationLogs.AsNoTracking()
            .SingleAsync(n => n.AppointmentId == appt.Id && n.Channel == NotificationChannel.WhatsAppLink);
        Assert.Equal(NotificationTemplateKey.BookingConfirmed, waLog.TemplateKey);
    }

    [Fact]
    public async Task Transition_ConfirmedAfterEnd_Returns422TransitionGuardFailed()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);

        // Ended at 10:05 Cairo (< 11:00 Cairo), leaving buffer clear before 10:30.
        var endedAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 30),
            durationMinutes: 30, status: AppointmentStatus.Pending);

        var resp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{endedAppt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Confirmed, null, endedAppt.RowVersion),
            StaffOpsTestData.JsonOptions);

        using (await StaffOpsTestData.AssertProblemDetailsAsync(resp, HttpStatusCode.UnprocessableEntity, "transition-guard-failed")) { }

        // Exact EndUtc boundary (nowUtc == EndUtc -> 11:00 == 11:00) is also rejected.
        var exactBoundaryAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 30),
            durationMinutes: 30, status: AppointmentStatus.Pending);

        var exactResp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{exactBoundaryAppt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Confirmed, null, exactBoundaryAppt.RowVersion),
            StaffOpsTestData.JsonOptions);

        using (await StaffOpsTestData.AssertProblemDetailsAsync(exactResp, HttpStatusCode.UnprocessableEntity, "transition-guard-failed")) { }
    }

    [Fact]
    public async Task Transition_ConfirmedToCheckedIn_SameBusinessDay_Returns200()
    {
        // 2026-12-21 00:30 Cairo = 2026-12-20 22:30Z (different UTC date, same Cairo business day as 2026-12-21 10:00 Cairo).
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 0, 30), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0),
            status: AppointmentStatus.Confirmed);

        var resp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.CheckedIn, null, appt.RowVersion),
            StaffOpsTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var dto = await resp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(dto);
        Assert.Equal(AppointmentStatus.CheckedIn, dto.Status);
    }

    [Fact]
    public async Task Transition_TomorrowCheckIn_Returns422TransitionGuardFailed()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 23, 30), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);

        // 2026-12-22 00:00 Cairo (tomorrow in Cairo even though 22:00Z is close).
        var tomorrowAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 22, 0, 0),
            status: AppointmentStatus.Confirmed);

        var resp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{tomorrowAppt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.CheckedIn, null, tomorrowAppt.RowVersion),
            StaffOpsTestData.JsonOptions);

        using (await StaffOpsTestData.AssertProblemDetailsAsync(resp, HttpStatusCode.UnprocessableEntity, "transition-guard-failed")) { }
    }

    [Fact]
    public async Task Transition_NoShow_BeforeGrace_Returns422_AfterGrace_IncrementsCustomerNoShowCountAtomically_AndFreesSlotForRebooking()
    {
        var startUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        var clock = new AdjustableTimeProvider(new DateTimeOffset(startUtc.AddMinutes(10), TimeSpan.Zero)); // T+10m

        await using var factory = StaffOpsTestData.CreateFactory(
            fixture,
            time: clock,
            // Allow walk-in rebooking at the exact T+0 start time when T+16m (> default 15m backdate) is tested.
            extraSettings: new Dictionary<string, string?> { ["MawidFlow:WalkInBackdateMinutes"] = "20" });
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "NoShow Patient", "+201004445566");
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            startUtc, status: AppointmentStatus.Confirmed);

        // T+10 min < 15 min grace -> 422
        var earlyResp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.NoShow, null, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(earlyResp, HttpStatusCode.UnprocessableEntity, "transition-guard-failed")) { }

        // Advance to T+16 min -> 200 OK & NoShowCount == 1
        clock.Advance(TimeSpan.FromMinutes(6));
        var noShowResp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.NoShow, null, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, noShowResp.StatusCode);

        var noShowDto = await noShowResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(noShowDto);
        Assert.Equal(AppointmentStatus.NoShow, noShowDto.Status);
        Assert.Equal(1, noShowDto.Customer.NoShowCount);

        await using (var db = fixture.CreateDbContext())
        {
            var dbCustomer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id);
            Assert.Equal(1, dbCustomer.NoShowCount);
        }

        // Same slot is immediately freed in PostgreSQL exclusion constraint for rebooking -> 201 Created.
        var rebookResp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                startUtc,
                CustomerId: null,
                new WalkInCustomerInput("Replacement Patient", "+20", "01007771122", null, "ar")),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, rebookResp.StatusCode);
    }

    [Fact]
    public async Task Transition_NoShow_PreCommitFailure_RollsBackStatusAndNoShowCount()
    {
        var startUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        var clock = new AdjustableTimeProvider(new DateTimeOffset(startUtc.AddMinutes(20), TimeSpan.Zero));
        var interceptor = new PreCommitFailTransactionInterceptor();

        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock, preCommitInterceptor: interceptor);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Rollback Patient", "+201009990011");
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            startUtc, status: AppointmentStatus.Confirmed);

        interceptor.Arm();
        var resp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.NoShow, null, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        interceptor.Disarm();

        using (await StaffOpsTestData.AssertProblemDetailsAsync(resp, HttpStatusCode.InternalServerError, "internal-error")) { }
        Assert.Equal(1, interceptor.FailureCount);

        await using var db = fixture.CreateDbContext();
        var dbAppt = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == appt.Id);
        var dbCustomer = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id);
        Assert.Equal(AppointmentStatus.Confirmed, dbAppt.Status);
        Assert.Equal(0, dbCustomer.NoShowCount);
    }

    [Fact]
    public async Task Transition_Cancel_AsStaff_SucceedsAfterPublicCutoff_LogsBookingCancelled_AndFreesSlot()
    {
        var slotUtc = StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0);
        // 30 minutes before start (< 12h public cancellation cutoff).
        var clock = new AdjustableTimeProvider(new DateTimeOffset(slotUtc.AddMinutes(-30), TimeSpan.Zero));
        var emailSender = new StubEmailSender();

        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock, emailSender: emailSender);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Cancel Patient", "+201001234999", "cancel@example.com", "en");
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            slotUtc, status: AppointmentStatus.Confirmed);

        var resp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Cancelled, "Patient called to cancel", appt.RowVersion),
            StaffOpsTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        var cancelled = await resp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(cancelled);
        Assert.Equal(AppointmentStatus.Cancelled, cancelled.Status);
        Assert.Equal("Patient called to cancel", cancelled.CancellationReason);
        Assert.Equal(clock.GetUtcNow().UtcDateTime, cancelled.CancelledAtUtc);

        await emailSender.WaitForCallsAsync(1);
        var emailLog = await StaffOpsTestData.WaitForEmailLogAsync(
            fixture,
            l => l.AppointmentId == appt.Id
                 && l.Channel == NotificationChannel.Email
                 && l.Status == NotificationStatus.Sent);
        Assert.Equal(NotificationTemplateKey.BookingCancelled, emailLog.TemplateKey);

        // Slot is freed for immediate walk-in rebooking.
        var rebookResp = await client.PostAsJsonAsync(
            "/api/admin/appointments",
            new CreateWalkInAppointmentRequest(
                schedule.Service.Id,
                schedule.Provider.Id,
                slotUtc,
                CustomerId: null,
                new WalkInCustomerInput("New Patient", "+20", "01008887766", null, "ar")),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, rebookResp.StatusCode);
    }

    [Fact]
    public async Task Transition_Provider_OwnCheckedInToCompleted_Returns200_UnauthorizedOwnTransitionReturns403_ForeignIdReturns404()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var (providerClient, providerUser, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(
            factory, StaffRoles.Provider, ProviderLink.Active);

        var ownProviderId = providerUser.ProviderId!.Value;
        var service = await CatalogTestData.SeedServiceAsync(factory.Services, price: 500m);
        await StaffOpsTestData.LinkProviderServicesAsync(factory.Services, ownProviderId, service.Id);
        var otherProvider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);

        var ownCustomer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Own Patient", "+201001231234", "own@example.com");
        var foreignCustomer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Foreign Patient", "+201009991234", "foreign@example.com");

        var ownCheckedIn = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, ownCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0),
            status: AppointmentStatus.CheckedIn, priceSnapshot: 500m);
        var ownConfirmed = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, ownCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0),
            status: AppointmentStatus.Confirmed, priceSnapshot: 500m);
        var foreignCheckedIn = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, otherProvider.Id, service.Id, foreignCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0),
            status: AppointmentStatus.CheckedIn);
        var foreignConfirmed = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, otherProvider.Id, service.Id, foreignCustomer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 11, 0),
            status: AppointmentStatus.Confirmed);

        // Own CheckedIn -> Completed succeeds with Provider projection (no priceSnapshot, no email, masked phone).
        var completeResp = await providerClient.PostAsJsonAsync(
            $"/api/admin/appointments/{ownCheckedIn.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Completed, null, ownCheckedIn.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, completeResp.StatusCode);

        using (var doc = JsonDocument.Parse(await completeResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Completed", doc.RootElement.GetProperty("status").GetString());
            Assert.False(doc.RootElement.TryGetProperty("priceSnapshot", out _));
            var cust = doc.RootElement.GetProperty("customer");
            Assert.False(cust.TryGetProperty("email", out _));
            Assert.Equal("***1234", cust.GetProperty("phone").GetString());
        }

        // Own unauthorized transition (Confirmed -> Cancelled) -> 403 forbidden.
        var ownForbiddenResp = await providerClient.PostAsJsonAsync(
            $"/api/admin/appointments/{ownConfirmed.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Cancelled, "Not allowed", ownConfirmed.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(ownForbiddenResp, HttpStatusCode.Forbidden, "forbidden")) { }

        // Foreign CheckedIn -> Completed -> 404 not-found.
        var foreignCompletedResp = await providerClient.PostAsJsonAsync(
            $"/api/admin/appointments/{foreignCheckedIn.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Completed, null, foreignCheckedIn.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(foreignCompletedResp, HttpStatusCode.NotFound, "not-found")) { }

        // Foreign Confirmed -> Cancelled (unauthorized target status) AND stale rowVersion -> MUST return 404 not-found (never 403 or 409).
        var foreignStaleUnauthorizedResp = await providerClient.PostAsJsonAsync(
            $"/api/admin/appointments/{foreignConfirmed.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Cancelled, "IDOR attempt", 999999u),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(foreignStaleUnauthorizedResp, HttpStatusCode.NotFound, "not-found")) { }
    }

    [Fact]
    public async Task Transition_StaleRowVersion_Returns409ConcurrencyConflict_AndTerminalStatus_Returns409InvalidTransition()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 9, 0), TimeSpan.Zero));
        await using var factory = StaffOpsTestData.CreateFactory(fixture, time: clock);
        var auth = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        using var client = auth.Client;

        var schedule = await BookingTestData.SeedScheduleAsync(factory.Services);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);
        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, schedule.Provider.Id, schedule.Service.Id, customer.Id,
            StaffOpsTestData.CairoLocalToUtc(2026, 12, 21, 10, 0),
            status: AppointmentStatus.Pending);

        var confirmResp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Confirmed, null, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, confirmResp.StatusCode);
        var confirmed = await confirmResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(confirmed);

        var staleResp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.CheckedIn, null, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(staleResp, HttpStatusCode.Conflict, "concurrency-conflict")) { }

        var cancelResp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Cancelled, "No longer needed", confirmed.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, cancelResp.StatusCode);
        var cancelled = await cancelResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(cancelled);

        var terminalResp = await client.PostAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/transitions",
            new TransitionAppointmentRequest(AppointmentStatus.Confirmed, null, cancelled.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(terminalResp, HttpStatusCode.Conflict, "invalid-transition")) { }
    }

    [Fact]
    public async Task Notes_SavesScriptLiterally_Enforces4000Max_EnforcesXmin409_AllowsAnyStatus_AndProviderForeignIdReturns404()
    {
        await using var factory = StaffOpsTestData.CreateFactory(fixture);
        var (adminClient, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        var (providerClient, providerUser, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(
            factory, StaffRoles.Provider, ProviderLink.Active);

        var ownProviderId = providerUser.ProviderId!.Value;
        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        await StaffOpsTestData.LinkProviderServicesAsync(factory.Services, ownProviderId, service.Id);
        var otherProvider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);
        var customer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Notes Patient", "+201001231234", "notes@example.com");

        var completedAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, customer.Id,
            new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc), status: AppointmentStatus.Completed);
        var cancelledAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, customer.Id,
            new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc), status: AppointmentStatus.Cancelled);
        var noShowAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, ownProviderId, service.Id, customer.Id,
            new DateTime(2026, 12, 21, 11, 0, 0, DateTimeKind.Utc), status: AppointmentStatus.NoShow);
        var foreignAppt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, otherProvider.Id, service.Id, customer.Id,
            new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc), status: AppointmentStatus.Confirmed);

        const string literalScript = "<script>alert('xss')</script> & plain clinical note";
        var scriptResp = await providerClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{completedAppt.Id}/notes",
            new UpdateAppointmentNotesRequest(literalScript, completedAppt.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, scriptResp.StatusCode);

        using (var scriptDoc = JsonDocument.Parse(await scriptResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(literalScript, scriptDoc.RootElement.GetProperty("internalNotes").GetString());
            Assert.False(scriptDoc.RootElement.TryGetProperty("priceSnapshot", out _));
            Assert.False(scriptDoc.RootElement.GetProperty("customer").TryGetProperty("email", out _));
            Assert.Equal("***1234", scriptDoc.RootElement.GetProperty("customer").GetProperty("phone").GetString());
        }

        await using (var db = fixture.CreateDbContext())
        {
            var saved = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == completedAppt.Id);
            Assert.Equal(literalScript, saved.InternalNotes);
        }

        // Stale rowVersion from before the script update -> 409 concurrency-conflict.
        var staleResp = await adminClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{completedAppt.Id}/notes",
            new UpdateAppointmentNotesRequest("Overwriting stale", completedAppt.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(staleResp, HttpStatusCode.Conflict, "concurrency-conflict")) { }

        // 4000 chars allowed on Cancelled; 4001 chars rejected with 400 validation-failed.
        var maxResp = await adminClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{cancelledAppt.Id}/notes",
            new UpdateAppointmentNotesRequest(new string('A', 4000), cancelledAppt.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, maxResp.StatusCode);

        var overMaxResp = await adminClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{noShowAppt.Id}/notes",
            new UpdateAppointmentNotesRequest(new string('B', 4001), noShowAppt.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(overMaxResp, HttpStatusCode.BadRequest, "validation-failed")) { }

        // Allowed on NoShow status.
        var noShowNotesResp = await adminClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{noShowAppt.Id}/notes",
            new UpdateAppointmentNotesRequest("Patient called later", noShowAppt.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, noShowNotesResp.StatusCode);

        // Provider foreign ID -> 404 not-found (even with stale rowVersion).
        var foreignResp = await providerClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{foreignAppt.Id}/notes",
            new UpdateAppointmentNotesRequest("IDOR note", 999999u),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(foreignResp, HttpStatusCode.NotFound, "not-found")) { }
    }

    [Fact]
    public async Task Payment_AcceptsValidStatuses_RejectsRefunded400_EnforcesXmin409_ForbidsProvider403_AndNeverInvokesPaymentGateway()
    {
        await using var factory = StaffOpsTestData.CreateFactory(
            fixture,
            configureExtraServices: services =>
            {
                services.RemoveAll<IPaymentGateway>();
                services.AddScoped<IPaymentGateway>(_ =>
                    throw new InvalidOperationException("IPaymentGateway must never be resolved or invoked."));
            });

        var (deskClient, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        var (providerClient, providerUser, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(
            factory, StaffRoles.Provider, ProviderLink.Active);

        var providerId = providerUser.ProviderId!.Value;
        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        await StaffOpsTestData.LinkProviderServicesAsync(factory.Services, providerId, service.Id);
        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services);

        var appt = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, providerId, service.Id, customer.Id,
            new DateTime(2026, 12, 21, 10, 0, 0, DateTimeKind.Utc));

        // Valid statuses: DepositPaid -> PaidAtDesk -> Unpaid.
        var depositResp = await deskClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/payment",
            new UpdateAppointmentPaymentRequest(PaymentStatus.DepositPaid, appt.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, depositResp.StatusCode);
        var depositDto = await depositResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(depositDto);
        Assert.Equal(PaymentStatus.DepositPaid, depositDto.PaymentStatus);

        var paidAtDeskResp = await deskClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/payment",
            new UpdateAppointmentPaymentRequest(PaymentStatus.PaidAtDesk, depositDto.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, paidAtDeskResp.StatusCode);
        var paidAtDeskDto = await paidAtDeskResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(paidAtDeskDto);
        Assert.Equal(PaymentStatus.PaidAtDesk, paidAtDeskDto.PaymentStatus);

        var unpaidResp = await deskClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/payment",
            new UpdateAppointmentPaymentRequest(PaymentStatus.Unpaid, paidAtDeskDto.RowVersion),
            StaffOpsTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, unpaidResp.StatusCode);
        var unpaidDto = await unpaidResp.Content.ReadFromJsonAsync<AppointmentDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(unpaidDto);
        Assert.Equal(PaymentStatus.Unpaid, unpaidDto.PaymentStatus);

        // Stale xmin -> 409 concurrency-conflict.
        var staleResp = await deskClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/payment",
            new UpdateAppointmentPaymentRequest(PaymentStatus.PaidAtDesk, depositDto.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(staleResp, HttpStatusCode.Conflict, "concurrency-conflict")) { }

        // "Refunded" is not a valid PaymentStatus -> 400 validation-failed.
        using var refundedContent = new StringContent(
            JsonSerializer.Serialize(new { paymentStatus = "Refunded", rowVersion = unpaidDto.RowVersion }),
            Encoding.UTF8,
            "application/json");
        var refundedResp = await deskClient.PatchAsync($"/api/admin/appointments/{appt.Id}/payment", refundedContent);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(refundedResp, HttpStatusCode.BadRequest, "validation-failed")) { }

        // Provider caller -> 403 forbidden.
        var providerResp = await providerClient.PatchAsJsonAsync(
            $"/api/admin/appointments/{appt.Id}/payment",
            new UpdateAppointmentPaymentRequest(PaymentStatus.PaidAtDesk, unpaidDto.RowVersion),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(providerResp, HttpStatusCode.Forbidden, "forbidden")) { }
    }
}
