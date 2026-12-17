namespace MawidFlow.Domain.Appointments;

public enum AppointmentActorRole
{
    Public,
    Admin,
    Receptionist,
    Provider
}

public sealed record AppointmentActor(AppointmentActorRole Role, Guid? ProviderId = null);
