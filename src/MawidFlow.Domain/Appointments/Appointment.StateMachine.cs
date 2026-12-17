using MawidFlow.Domain.Appointments;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Enums;

namespace MawidFlow.Domain.Entities;

public partial class Appointment
{
    public static Appointment CreatePublic(
        Guid id,
        string referenceCode,
        Guid customerId,
        Guid providerId,
        Guid serviceId,
        DateTime startUtc,
        int durationMinutes,
        int bufferMinutes,
        decimal priceSnapshot,
        DateTime nowUtc) =>
        CreateCore(
            id,
            referenceCode,
            customerId,
            providerId,
            serviceId,
            startUtc,
            durationMinutes,
            bufferMinutes,
            priceSnapshot,
            AppointmentStatus.Pending,
            createdByUserId: null,
            nowUtc);

    public static Appointment CreateWalkIn(
        Guid id,
        string referenceCode,
        Guid customerId,
        Guid providerId,
        Guid serviceId,
        DateTime startUtc,
        int durationMinutes,
        int bufferMinutes,
        decimal priceSnapshot,
        Guid createdByUserId,
        DateTime nowUtc) =>
        CreateCore(
            id,
            referenceCode,
            customerId,
            providerId,
            serviceId,
            startUtc,
            durationMinutes,
            bufferMinutes,
            priceSnapshot,
            AppointmentStatus.Confirmed,
            createdByUserId,
            nowUtc);

    private static Appointment CreateCore(
        Guid id,
        string referenceCode,
        Guid customerId,
        Guid providerId,
        Guid serviceId,
        DateTime startUtc,
        int durationMinutes,
        int bufferMinutes,
        decimal priceSnapshot,
        AppointmentStatus status,
        Guid? createdByUserId,
        DateTime nowUtc)
    {
        if (startUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("startUtc must be UTC.", nameof(startUtc));
        }

        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("nowUtc must be UTC.", nameof(nowUtc));
        }

        return new Appointment
        {
            Id = id,
            ReferenceCode = referenceCode,
            CustomerId = customerId,
            ProviderId = providerId,
            ServiceId = serviceId,
            StartUtc = startUtc,
            EndUtc = startUtc.AddMinutes(durationMinutes),
            BufferEndUtc = startUtc.AddMinutes(durationMinutes + bufferMinutes),
            Status = status,
            PaymentStatus = PaymentStatus.Unpaid,
            PriceSnapshot = priceSnapshot,
            CreatedByUserId = createdByUserId,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        };
    }

    public AppointmentTransitionOutcome TransitionTo(
        AppointmentStatus targetStatus,
        AppointmentActor actor,
        DateTime nowUtc,
        BusinessSettings settings,
        int noShowGraceMinutes = 15,
        string? cancellationReason = null)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("nowUtc must be UTC.", nameof(nowUtc));
        }

        if (actor.Role == AppointmentActorRole.Provider && actor.ProviderId != ProviderId)
        {
            throw new DomainException(DomainErrors.NotFound("Appointment not found."));
        }

        var fromStatus = Status;
        AppointmentTransitionOutcome outcome;

        switch ((fromStatus, targetStatus))
        {
            case (AppointmentStatus.Pending, AppointmentStatus.Confirmed):
                if (actor.Role is not (AppointmentActorRole.Admin or AppointmentActorRole.Receptionist))
                {
                    throw new DomainException(DomainErrors.Forbidden());
                }

                if (nowUtc >= EndUtc)
                {
                    throw new DomainException(DomainErrors.TransitionGuardFailed("Cannot confirm an appointment after it has ended."));
                }

                outcome = new AppointmentTransitionOutcome(fromStatus, targetStatus, false, NotificationTemplateKey.BookingConfirmed, false);
                break;

            case (AppointmentStatus.Pending or AppointmentStatus.Confirmed, AppointmentStatus.Cancelled):
                if (actor.Role is not (AppointmentActorRole.Admin or AppointmentActorRole.Receptionist or AppointmentActorRole.Public))
                {
                    throw new DomainException(DomainErrors.Forbidden());
                }

                if (actor.Role == AppointmentActorRole.Public && nowUtc > StartUtc.AddHours(-settings.CancellationCutoffHours))
                {
                    throw new DomainException(DomainErrors.CancellationCutoffPassed());
                }

                CancelledAtUtc = nowUtc;
                CancellationReason = string.IsNullOrWhiteSpace(cancellationReason) ? null : cancellationReason.Trim();
                outcome = new AppointmentTransitionOutcome(fromStatus, targetStatus, false, NotificationTemplateKey.BookingCancelled, true);
                break;

            case (AppointmentStatus.Pending or AppointmentStatus.Confirmed, AppointmentStatus.NoShow):
                if (actor.Role is not (AppointmentActorRole.Admin or AppointmentActorRole.Receptionist))
                {
                    throw new DomainException(DomainErrors.Forbidden());
                }

                if (nowUtc < StartUtc.AddMinutes(noShowGraceMinutes))
                {
                    throw new DomainException(DomainErrors.TransitionGuardFailed("Cannot mark no-show before grace period elapses."));
                }

                outcome = new AppointmentTransitionOutcome(fromStatus, targetStatus, true, null, true);
                break;

            case (AppointmentStatus.Confirmed, AppointmentStatus.CheckedIn):
                if (actor.Role is not (AppointmentActorRole.Admin or AppointmentActorRole.Receptionist))
                {
                    throw new DomainException(DomainErrors.Forbidden());
                }

                var timeZone = TimeZoneInfo.FindSystemTimeZoneById(settings.TimeZoneId);
                if (TimeZoneInfo.ConvertTimeFromUtc(StartUtc, timeZone).Date != TimeZoneInfo.ConvertTimeFromUtc(nowUtc, timeZone).Date)
                {
                    throw new DomainException(DomainErrors.TransitionGuardFailed("Check-in is only allowed on the appointment's business-local date."));
                }

                outcome = new AppointmentTransitionOutcome(fromStatus, targetStatus, false, null, false);
                break;

            case (AppointmentStatus.CheckedIn, AppointmentStatus.Completed):
                if (actor.Role == AppointmentActorRole.Public)
                {
                    throw new DomainException(DomainErrors.Forbidden());
                }

                outcome = new AppointmentTransitionOutcome(fromStatus, targetStatus, false, null, false);
                break;

            default:
                throw new DomainException(DomainErrors.InvalidTransition($"Transition from {fromStatus} to {targetStatus} is not allowed."));
        }

        Status = targetStatus;
        UpdatedAtUtc = nowUtc;
        return outcome;
    }
}
