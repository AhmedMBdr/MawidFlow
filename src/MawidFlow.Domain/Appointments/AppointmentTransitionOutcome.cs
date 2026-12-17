using MawidFlow.Domain.Enums;

namespace MawidFlow.Domain.Appointments;

public sealed record AppointmentTransitionOutcome(
    AppointmentStatus FromStatus,
    AppointmentStatus ToStatus,
    bool IncrementNoShowCount,
    NotificationTemplateKey? NotificationTemplate,
    bool SlotReleased);
