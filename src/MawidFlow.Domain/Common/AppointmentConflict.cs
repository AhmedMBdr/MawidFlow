namespace MawidFlow.Domain.Common;

public sealed record AppointmentConflict(Guid AppointmentId, string ReferenceCode, DateTime StartUtc);
