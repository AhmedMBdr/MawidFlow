using MawidFlow.Domain.Appointments;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using Xunit;

namespace MawidFlow.UnitTests.Domain;

public sealed class AppointmentStateMachineTests
{
    private static readonly Guid DefaultProviderId = Guid.Parse("0193f1a2-0000-7000-8000-000000000001");
    private static readonly Guid OtherProviderId = Guid.Parse("0193f1a2-0000-7000-8000-000000000002");
    private static readonly Guid DefaultCustomerId = Guid.Parse("0193f1a2-0000-7000-8000-000000000010");
    private static readonly Guid DefaultServiceId = Guid.Parse("0193f1a2-0000-7000-8000-000000000020");
    private static readonly Guid DefaultStaffUserId = Guid.Parse("0193f1a2-0000-7000-8000-000000000030");

    private static BusinessSettings DefaultSettings() => new()
    {
        TimeZoneId = "Africa/Cairo",
        CancellationCutoffHours = 12
    };

    private static Appointment CreateAppointment(
        AppointmentStatus status,
        DateTime? startUtc = null,
        DateTime? endUtc = null)
    {
        var start = startUtc ?? new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var end = endUtc ?? start.AddMinutes(30);
        return new Appointment
        {
            Id = EntityId.New(),
            ReferenceCode = "MWF-2026-0001",
            CustomerId = DefaultCustomerId,
            ProviderId = DefaultProviderId,
            ServiceId = DefaultServiceId,
            StartUtc = start,
            EndUtc = end,
            BufferEndUtc = end.AddMinutes(10),
            Status = status,
            PriceSnapshot = 250m,
            CreatedAtUtc = start.AddDays(-1),
            UpdatedAtUtc = start.AddDays(-1)
        };
    }

    public static TheoryData<AppointmentStatus, AppointmentStatus> RejectedTransitionPairs()
    {
        var allowed = new HashSet<(AppointmentStatus, AppointmentStatus)>
        {
            (AppointmentStatus.Pending, AppointmentStatus.Confirmed),
            (AppointmentStatus.Pending, AppointmentStatus.Cancelled),
            (AppointmentStatus.Confirmed, AppointmentStatus.Cancelled),
            (AppointmentStatus.Pending, AppointmentStatus.NoShow),
            (AppointmentStatus.Confirmed, AppointmentStatus.NoShow),
            (AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn),
            (AppointmentStatus.CheckedIn, AppointmentStatus.Completed)
        };

        var data = new TheoryData<AppointmentStatus, AppointmentStatus>();
        foreach (var from in Enum.GetValues<AppointmentStatus>())
        {
            foreach (var to in Enum.GetValues<AppointmentStatus>())
            {
                if (!allowed.Contains((from, to)))
                {
                    data.Add(from, to);
                }
            }
        }

        return data;
    }

    [Fact]
    public void RejectedTransitionPairs_EnumeratesExactly29Pairs()
    {
        Assert.Equal(29, RejectedTransitionPairs().Count);
    }

    [Theory]
    [MemberData(nameof(RejectedTransitionPairs))]
    public void TransitionTo_RejectedPair_Throws409InvalidTransition_AndLeavesStatusUnchanged(
        AppointmentStatus from,
        AppointmentStatus to)
    {
        var appointment = CreateAppointment(from);
        var actor = new AppointmentActor(AppointmentActorRole.Admin);
        var nowUtc = new DateTime(2026, 6, 15, 10, 20, 0, DateTimeKind.Utc);

        var ex = Assert.Throws<DomainException>(() =>
            appointment.TransitionTo(to, actor, nowUtc, DefaultSettings()));

        Assert.Equal(409, ex.Error.Status);
        Assert.Equal("invalid-transition", ex.Error.Code);
        Assert.Equal(from, appointment.Status);
    }

    public static TheoryData<AppointmentStatus, AppointmentStatus, AppointmentActorRole, bool, NotificationTemplateKey?, bool> AllowedTransitionsData() =>
        new()
        {
            // T3: Pending -> Confirmed
            { AppointmentStatus.Pending, AppointmentStatus.Confirmed, AppointmentActorRole.Admin, false, NotificationTemplateKey.BookingConfirmed, false },
            { AppointmentStatus.Pending, AppointmentStatus.Confirmed, AppointmentActorRole.Receptionist, false, NotificationTemplateKey.BookingConfirmed, false },

            // T4: Pending -> Cancelled
            { AppointmentStatus.Pending, AppointmentStatus.Cancelled, AppointmentActorRole.Admin, false, NotificationTemplateKey.BookingCancelled, true },
            { AppointmentStatus.Pending, AppointmentStatus.Cancelled, AppointmentActorRole.Receptionist, false, NotificationTemplateKey.BookingCancelled, true },
            { AppointmentStatus.Pending, AppointmentStatus.Cancelled, AppointmentActorRole.Public, false, NotificationTemplateKey.BookingCancelled, true },

            // T5: Confirmed -> Cancelled
            { AppointmentStatus.Confirmed, AppointmentStatus.Cancelled, AppointmentActorRole.Admin, false, NotificationTemplateKey.BookingCancelled, true },
            { AppointmentStatus.Confirmed, AppointmentStatus.Cancelled, AppointmentActorRole.Receptionist, false, NotificationTemplateKey.BookingCancelled, true },
            { AppointmentStatus.Confirmed, AppointmentStatus.Cancelled, AppointmentActorRole.Public, false, NotificationTemplateKey.BookingCancelled, true },

            // T6: Pending -> NoShow
            { AppointmentStatus.Pending, AppointmentStatus.NoShow, AppointmentActorRole.Admin, true, null, true },
            { AppointmentStatus.Pending, AppointmentStatus.NoShow, AppointmentActorRole.Receptionist, true, null, true },

            // T7: Confirmed -> NoShow
            { AppointmentStatus.Confirmed, AppointmentStatus.NoShow, AppointmentActorRole.Admin, true, null, true },
            { AppointmentStatus.Confirmed, AppointmentStatus.NoShow, AppointmentActorRole.Receptionist, true, null, true },

            // T8: Confirmed -> CheckedIn
            { AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn, AppointmentActorRole.Admin, false, null, false },
            { AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn, AppointmentActorRole.Receptionist, false, null, false },

            // T9: CheckedIn -> Completed
            { AppointmentStatus.CheckedIn, AppointmentStatus.Completed, AppointmentActorRole.Admin, false, null, false },
            { AppointmentStatus.CheckedIn, AppointmentStatus.Completed, AppointmentActorRole.Receptionist, false, null, false },
            { AppointmentStatus.CheckedIn, AppointmentStatus.Completed, AppointmentActorRole.Provider, false, null, false }
        };

    [Theory]
    [MemberData(nameof(AllowedTransitionsData))]
    public void TransitionTo_AllowedTransitionWithAuthorizedRole_MutatesAndReturnsOutcome(
        AppointmentStatus from,
        AppointmentStatus to,
        AppointmentActorRole role,
        bool expectedNoShowIncrement,
        NotificationTemplateKey? expectedTemplate,
        bool expectedSlotReleased)
    {
        var startUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var appointment = CreateAppointment(from, startUtc);
        var actor = role == AppointmentActorRole.Provider
            ? new AppointmentActor(role, DefaultProviderId)
            : new AppointmentActor(role);

        var nowUtc = to switch
        {
            AppointmentStatus.Cancelled => startUtc.AddHours(-13),
            AppointmentStatus.NoShow => startUtc.AddMinutes(15),
            _ => startUtc.AddMinutes(5)
        };

        var reason = to == AppointmentStatus.Cancelled ? "  Patient requested  " : null;

        var outcome = appointment.TransitionTo(to, actor, nowUtc, DefaultSettings(), noShowGraceMinutes: 15, cancellationReason: reason);

        Assert.Equal(to, appointment.Status);
        Assert.Equal(nowUtc, appointment.UpdatedAtUtc);
        Assert.Equal(from, outcome.FromStatus);
        Assert.Equal(to, outcome.ToStatus);
        Assert.Equal(expectedNoShowIncrement, outcome.IncrementNoShowCount);
        Assert.Equal(expectedTemplate, outcome.NotificationTemplate);
        Assert.Equal(expectedSlotReleased, outcome.SlotReleased);

        if (to == AppointmentStatus.Cancelled)
        {
            Assert.Equal(nowUtc, appointment.CancelledAtUtc);
            Assert.Equal("Patient requested", appointment.CancellationReason);
        }
        else
        {
            Assert.Null(appointment.CancelledAtUtc);
        }
    }

    public static TheoryData<AppointmentStatus, AppointmentStatus, AppointmentActorRole> UnauthorizedRolesData() =>
        new()
        {
            // T3: Pending -> Confirmed (only Admin, Receptionist)
            { AppointmentStatus.Pending, AppointmentStatus.Confirmed, AppointmentActorRole.Public },
            { AppointmentStatus.Pending, AppointmentStatus.Confirmed, AppointmentActorRole.Provider },

            // T4: Pending -> Cancelled (Admin, Receptionist, Public; NOT Provider)
            { AppointmentStatus.Pending, AppointmentStatus.Cancelled, AppointmentActorRole.Provider },

            // T5: Confirmed -> Cancelled (Admin, Receptionist, Public; NOT Provider)
            { AppointmentStatus.Confirmed, AppointmentStatus.Cancelled, AppointmentActorRole.Provider },

            // T6: Pending -> NoShow (only Admin, Receptionist)
            { AppointmentStatus.Pending, AppointmentStatus.NoShow, AppointmentActorRole.Public },
            { AppointmentStatus.Pending, AppointmentStatus.NoShow, AppointmentActorRole.Provider },

            // T7: Confirmed -> NoShow (only Admin, Receptionist)
            { AppointmentStatus.Confirmed, AppointmentStatus.NoShow, AppointmentActorRole.Public },
            { AppointmentStatus.Confirmed, AppointmentStatus.NoShow, AppointmentActorRole.Provider },

            // T8: Confirmed -> CheckedIn (only Admin, Receptionist)
            { AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn, AppointmentActorRole.Public },
            { AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn, AppointmentActorRole.Provider },

            // T9: CheckedIn -> Completed (Admin, Receptionist, own Provider; NOT Public)
            { AppointmentStatus.CheckedIn, AppointmentStatus.Completed, AppointmentActorRole.Public }
        };

    [Theory]
    [MemberData(nameof(UnauthorizedRolesData))]
    public void TransitionTo_UnauthorizedRole_Throws403Forbidden(
        AppointmentStatus from,
        AppointmentStatus to,
        AppointmentActorRole role)
    {
        var appointment = CreateAppointment(from);
        var actor = role == AppointmentActorRole.Provider
            ? new AppointmentActor(role, DefaultProviderId)
            : new AppointmentActor(role);

        var ex = Assert.Throws<DomainException>(() =>
            appointment.TransitionTo(to, actor, appointment.StartUtc.AddMinutes(5), DefaultSettings()));

        Assert.Equal(403, ex.Error.Status);
        Assert.Equal("forbidden", ex.Error.Code);
        Assert.Equal(from, appointment.Status);
    }

    [Fact]
    public void TransitionTo_ProviderWithForeignProviderId_Throws404NotFound()
    {
        var checkedIn = CreateAppointment(AppointmentStatus.CheckedIn);
        var pending = CreateAppointment(AppointmentStatus.Pending);
        var foreignProvider = new AppointmentActor(AppointmentActorRole.Provider, OtherProviderId);
        var nowUtc = checkedIn.StartUtc.AddMinutes(5);

        var ex1 = Assert.Throws<DomainException>(() =>
            checkedIn.TransitionTo(AppointmentStatus.Completed, foreignProvider, nowUtc, DefaultSettings()));
        Assert.Equal(404, ex1.Error.Status);
        Assert.Equal("not-found", ex1.Error.Code);

        var ex2 = Assert.Throws<DomainException>(() =>
            pending.TransitionTo(AppointmentStatus.Confirmed, foreignProvider, nowUtc, DefaultSettings()));
        Assert.Equal(404, ex2.Error.Status);
        Assert.Equal("not-found", ex2.Error.Code);
    }

    [Fact]
    public void TransitionTo_OwnProviderCallingUndefinedTransition_Throws409InvalidTransition()
    {
        var confirmed = CreateAppointment(AppointmentStatus.Confirmed);
        var ownProvider = new AppointmentActor(AppointmentActorRole.Provider, DefaultProviderId);

        var ex = Assert.Throws<DomainException>(() =>
            confirmed.TransitionTo(AppointmentStatus.Completed, ownProvider, confirmed.StartUtc.AddMinutes(5), DefaultSettings()));

        Assert.Equal(409, ex.Error.Status);
        Assert.Equal("invalid-transition", ex.Error.Code);
    }

    [Fact]
    public void TransitionTo_T3Confirm_BoundaryAtEndUtc()
    {
        var startUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var endUtc = startUtc.AddMinutes(30);
        var admin = new AppointmentActor(AppointmentActorRole.Admin);

        var validAppointment = CreateAppointment(AppointmentStatus.Pending, startUtc, endUtc);
        var outcome = validAppointment.TransitionTo(
            AppointmentStatus.Confirmed,
            admin,
            endUtc.AddSeconds(-1),
            DefaultSettings());
        Assert.Equal(AppointmentStatus.Confirmed, outcome.ToStatus);

        var expiredAppointment = CreateAppointment(AppointmentStatus.Pending, startUtc, endUtc);
        var ex = Assert.Throws<DomainException>(() =>
            expiredAppointment.TransitionTo(
                AppointmentStatus.Confirmed,
                admin,
                endUtc,
                DefaultSettings()));
        Assert.Equal(422, ex.Error.Status);
        Assert.Equal("transition-guard-failed", ex.Error.Code);
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending)]
    [InlineData(AppointmentStatus.Confirmed)]
    public void TransitionTo_T4T5Cancel_PublicCutoffBoundaryAndReasonTrimming(AppointmentStatus from)
    {
        var startUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var settings = DefaultSettings();
        var deadline = startUtc.AddHours(-settings.CancellationCutoffHours);
        var publicActor = new AppointmentActor(AppointmentActorRole.Public);

        // Exact deadline passes; whitespace reason becomes null
        var atDeadline = CreateAppointment(from, startUtc);
        var outcome = atDeadline.TransitionTo(
            AppointmentStatus.Cancelled,
            publicActor,
            deadline,
            settings,
            cancellationReason: "   ");
        Assert.Equal(AppointmentStatus.Cancelled, outcome.ToStatus);
        Assert.Null(atDeadline.CancellationReason);

        // 1 second past deadline fails with 422 cancellation-cutoff-passed
        var pastDeadline = CreateAppointment(from, startUtc);
        var ex = Assert.Throws<DomainException>(() =>
            pastDeadline.TransitionTo(
                AppointmentStatus.Cancelled,
                publicActor,
                deadline.AddSeconds(1),
                settings,
                cancellationReason: "Too late"));
        Assert.Equal(422, ex.Error.Status);
        Assert.Equal("cancellation-cutoff-passed", ex.Error.Code);
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending, AppointmentActorRole.Admin)]
    [InlineData(AppointmentStatus.Pending, AppointmentActorRole.Receptionist)]
    [InlineData(AppointmentStatus.Confirmed, AppointmentActorRole.Admin)]
    [InlineData(AppointmentStatus.Confirmed, AppointmentActorRole.Receptionist)]
    public void TransitionTo_T4T5Cancel_StaffSucceedsPastCutoff(
        AppointmentStatus from,
        AppointmentActorRole role)
    {
        var startUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var appointment = CreateAppointment(from, startUtc);
        var staff = new AppointmentActor(role);

        var outcome = appointment.TransitionTo(
            AppointmentStatus.Cancelled,
            staff,
            startUtc.AddHours(-1),
            DefaultSettings(),
            cancellationReason: "Clinic closed");

        Assert.Equal(AppointmentStatus.Cancelled, outcome.ToStatus);
        Assert.Equal("Clinic closed", appointment.CancellationReason);
    }

    [Theory]
    [InlineData(AppointmentStatus.Pending)]
    [InlineData(AppointmentStatus.Confirmed)]
    public void TransitionTo_T6T7NoShow_GraceBoundary(AppointmentStatus from)
    {
        var startUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var admin = new AppointmentActor(AppointmentActorRole.Admin);

        var tooEarly = CreateAppointment(from, startUtc);
        var ex = Assert.Throws<DomainException>(() =>
            tooEarly.TransitionTo(
                AppointmentStatus.NoShow,
                admin,
                startUtc.AddMinutes(14).AddSeconds(59),
                DefaultSettings(),
                noShowGraceMinutes: 15));
        Assert.Equal(422, ex.Error.Status);
        Assert.Equal("transition-guard-failed", ex.Error.Code);

        var exactGrace = CreateAppointment(from, startUtc);
        var outcomeExact = exactGrace.TransitionTo(
            AppointmentStatus.NoShow,
            admin,
            startUtc.AddMinutes(15),
            DefaultSettings(),
            noShowGraceMinutes: 15);
        Assert.True(outcomeExact.IncrementNoShowCount);
        Assert.Null(outcomeExact.NotificationTemplate);
        Assert.True(outcomeExact.SlotReleased);

        var afterGrace = CreateAppointment(from, startUtc);
        var outcomeAfter = afterGrace.TransitionTo(
            AppointmentStatus.NoShow,
            admin,
            startUtc.AddMinutes(16),
            DefaultSettings(),
            noShowGraceMinutes: 15);
        Assert.True(outcomeAfter.IncrementNoShowCount);
        Assert.Null(outcomeAfter.NotificationTemplate);
        Assert.True(outcomeAfter.SlotReleased);
    }

    [Fact]
    public void TransitionTo_T8CheckIn_TomorrowAndYesterdayFail_UtcMidnightCrossoverFollowsBusinessLocalDate()
    {
        var admin = new AppointmentActor(AppointmentActorRole.Admin);
        var settings = DefaultSettings(); // Africa/Cairo (+02:00 in Dec/Jan)

        // Tomorrow fails
        var tomorrowAppt = CreateAppointment(
            AppointmentStatus.Confirmed,
            new DateTime(2026, 6, 16, 10, 0, 0, DateTimeKind.Utc));
        var exTomorrow = Assert.Throws<DomainException>(() =>
            tomorrowAppt.TransitionTo(
                AppointmentStatus.CheckedIn,
                admin,
                new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc),
                settings));
        Assert.Equal(422, exTomorrow.Error.Status);
        Assert.Equal("transition-guard-failed", exTomorrow.Error.Code);

        // Yesterday fails
        var yesterdayAppt = CreateAppointment(
            AppointmentStatus.Confirmed,
            new DateTime(2026, 6, 14, 10, 0, 0, DateTimeKind.Utc));
        var exYesterday = Assert.Throws<DomainException>(() =>
            yesterdayAppt.TransitionTo(
                AppointmentStatus.CheckedIn,
                admin,
                new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc),
                settings));
        Assert.Equal(422, exYesterday.Error.Status);
        Assert.Equal("transition-guard-failed", exYesterday.Error.Code);

        // Review Focus #1: UTC-midnight crossover
        // StartUtc = 2026-12-31T22:30:00Z -> 2027-01-01 00:30 Africa/Cairo
        var midnightAppt = CreateAppointment(
            AppointmentStatus.Confirmed,
            new DateTime(2026, 12, 31, 22, 30, 0, DateTimeKind.Utc));

        // 2026-12-31T21:59:00Z -> 2026-12-31 23:59 Africa/Cairo (different local date -> fails)
        var exBeforeMidnight = Assert.Throws<DomainException>(() =>
            midnightAppt.TransitionTo(
                AppointmentStatus.CheckedIn,
                admin,
                new DateTime(2026, 12, 31, 21, 59, 0, DateTimeKind.Utc),
                settings));
        Assert.Equal(422, exBeforeMidnight.Error.Status);
        Assert.Equal("transition-guard-failed", exBeforeMidnight.Error.Code);

        // 2027-01-01T10:00:00Z -> 2027-01-01 12:00 Africa/Cairo (same local date -> succeeds)
        var outcome = midnightAppt.TransitionTo(
            AppointmentStatus.CheckedIn,
            admin,
            new DateTime(2027, 1, 1, 10, 0, 0, DateTimeKind.Utc),
            settings);
        Assert.Equal(AppointmentStatus.CheckedIn, outcome.ToStatus);
        Assert.Equal(AppointmentStatus.CheckedIn, midnightAppt.Status);
    }

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    public void TransitionTo_NonUtcNow_ThrowsArgumentException(DateTimeKind kind)
    {
        var appointment = CreateAppointment(AppointmentStatus.Pending);
        var admin = new AppointmentActor(AppointmentActorRole.Admin);
        var nonUtcNow = new DateTime(2026, 6, 15, 10, 0, 0, kind);

        Assert.Throws<ArgumentException>(() =>
            appointment.TransitionTo(AppointmentStatus.Confirmed, admin, nonUtcNow, DefaultSettings()));
    }

    [Fact]
    public void CreatePublic_SetsPendingStatus_NullCreatedBy_AndComputesEndAndBuffer()
    {
        var id = EntityId.New();
        var startUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var nowUtc = new DateTime(2026, 6, 14, 12, 0, 0, DateTimeKind.Utc);

        var appointment = Appointment.CreatePublic(
            id,
            "MWF-2026-0001",
            DefaultCustomerId,
            DefaultProviderId,
            DefaultServiceId,
            startUtc,
            durationMinutes: 30,
            bufferMinutes: 10,
            priceSnapshot: 200m,
            nowUtc);

        Assert.Equal(id, appointment.Id);
        Assert.Equal("MWF-2026-0001", appointment.ReferenceCode);
        Assert.Equal(AppointmentStatus.Pending, appointment.Status);
        Assert.Null(appointment.CreatedByUserId);
        Assert.Equal(startUtc, appointment.StartUtc);
        Assert.Equal(startUtc.AddMinutes(30), appointment.EndUtc);
        Assert.Equal(startUtc.AddMinutes(40), appointment.BufferEndUtc);
        Assert.Equal(200m, appointment.PriceSnapshot);
        Assert.Equal(nowUtc, appointment.CreatedAtUtc);
        Assert.Equal(nowUtc, appointment.UpdatedAtUtc);
    }

    [Fact]
    public void CreateWalkIn_SetsConfirmedStatus_AndCreatedByUserId()
    {
        var id = EntityId.New();
        var startUtc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var nowUtc = new DateTime(2026, 6, 15, 9, 55, 0, DateTimeKind.Utc);

        var appointment = Appointment.CreateWalkIn(
            id,
            "MWF-2026-0002",
            DefaultCustomerId,
            DefaultProviderId,
            DefaultServiceId,
            startUtc,
            durationMinutes: 45,
            bufferMinutes: 15,
            priceSnapshot: 350m,
            DefaultStaffUserId,
            nowUtc);

        Assert.Equal(id, appointment.Id);
        Assert.Equal(AppointmentStatus.Confirmed, appointment.Status);
        Assert.Equal(DefaultStaffUserId, appointment.CreatedByUserId);
        Assert.Equal(startUtc.AddMinutes(45), appointment.EndUtc);
        Assert.Equal(startUtc.AddMinutes(60), appointment.BufferEndUtc);
        Assert.Equal(nowUtc, appointment.CreatedAtUtc);
        Assert.Equal(nowUtc, appointment.UpdatedAtUtc);
    }

    [Fact]
    public void ConflictExceptions_ExposeExpectedDomainErrors()
    {
        var slot = new SlotConflictException();
        Assert.Equal(409, slot.Error.Status);
        Assert.Equal("slot-conflict", slot.Error.Code);

        var concurrency = new ConcurrencyConflictException();
        Assert.Equal(409, concurrency.Error.Status);
        Assert.Equal("concurrency-conflict", concurrency.Error.Code);

        var duplicate = new DuplicateResourceException();
        Assert.Equal(409, duplicate.Error.Status);
        Assert.Equal("duplicate-resource", duplicate.Error.Code);

        var refCollision = new ReferenceCodeCollisionException();
        Assert.Equal(409, refCollision.Error.Status);
        Assert.Equal("duplicate-resource", refCollision.Error.Code);

        var phoneCollision = new CustomerPhoneCollisionException();
        Assert.Equal(409, phoneCollision.Error.Status);
        Assert.Equal("duplicate-resource", phoneCollision.Error.Code);
    }

    [Fact]
    public void DomainErrors_MatchSection83Catalog()
    {
        var cases = new (DomainError Error, int Status, string Code)[]
        {
            (DomainErrors.ValidationFailed(), 400, "validation-failed"),
            (DomainErrors.Forbidden(), 403, "forbidden"),
            (DomainErrors.NotFound(), 404, "not-found"),
            (DomainErrors.SlotConflict(), 409, "slot-conflict"),
            (DomainErrors.ConcurrencyConflict(), 409, "concurrency-conflict"),
            (DomainErrors.InvalidTransition(), 409, "invalid-transition"),
            (DomainErrors.DuplicateResource(), 409, "duplicate-resource"),
            (DomainErrors.SlotUnavailable(), 422, "slot-unavailable"),
            (DomainErrors.TransitionGuardFailed(), 422, "transition-guard-failed"),
            (DomainErrors.CancellationCutoffPassed(), 422, "cancellation-cutoff-passed")
        };

        foreach (var (error, status, code) in cases)
        {
            Assert.Equal(status, error.Status);
            Assert.Equal(code, error.Code);
        }
    }

    [Fact]
    public void TransitionTo_ProviderWithNullProviderId_Throws404NotFound()
    {
        var appointment = CreateAppointment(AppointmentStatus.CheckedIn);
        var unlinkedProvider = new AppointmentActor(AppointmentActorRole.Provider, ProviderId: null);

        var ex = Assert.Throws<DomainException>(() =>
            appointment.TransitionTo(
                AppointmentStatus.Completed,
                unlinkedProvider,
                new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc),
                DefaultSettings()));

        Assert.Equal(404, ex.Error.Status);
        Assert.Equal("not-found", ex.Error.Code);
    }

    [Fact]
    public void Create_NonUtcTimestamps_ThrowArgumentException()
    {
        var utc = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var local = DateTime.SpecifyKind(utc, DateTimeKind.Local);

        Assert.Throws<ArgumentException>(() =>
            Appointment.CreatePublic(Guid.NewGuid(), "MWF-2026-1001", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), local, 30, 10, 100m, utc));
        Assert.Throws<ArgumentException>(() =>
            Appointment.CreateWalkIn(Guid.NewGuid(), "MWF-2026-1002", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), utc, 30, 10, 100m, Guid.NewGuid(), local));
    }
}
