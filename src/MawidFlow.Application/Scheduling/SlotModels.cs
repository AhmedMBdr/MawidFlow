using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Scheduling;

public enum SlotQueryMode
{
    Public,
    Staff
}

public sealed record AvailableSlot(DateTime StartUtc, DateTime EndUtc);

public sealed record ExistingAppointmentSlot(
    Guid Id,
    DateTime StartUtc,
    DateTime BufferEndUtc,
    AppointmentStatus Status);

public sealed record SlotCalculationRequest(
    Guid ProviderId,
    DateOnly Date,
    int ServiceDurationMinutes,
    int ServiceBufferMinutes,
    TimeZoneInfo BusinessTimeZone,
    SlotQueryMode Mode,
    IReadOnlyList<WorkingHour> WorkingHours,
    IReadOnlyList<ExistingAppointmentSlot> ExistingAppointments,
    IReadOnlyList<BlockedTimeSlot> BlockedSlots,
    Guid? ExcludeAppointmentId = null);

public sealed record SlotValidationRequest(
    Guid ProviderId,
    DateTime StartUtc,
    int ServiceDurationMinutes,
    int ServiceBufferMinutes,
    TimeZoneInfo BusinessTimeZone,
    SlotQueryMode Mode,
    IReadOnlyList<WorkingHour> WorkingHours,
    IReadOnlyList<ExistingAppointmentSlot> ExistingAppointments,
    IReadOnlyList<BlockedTimeSlot> BlockedSlots,
    Guid? ExcludeAppointmentId = null);
