using MawidFlow.Domain.Entities;

namespace MawidFlow.Application.Scheduling;

/// <summary>
/// Read-only scheduling snapshot for a service, provider, weekday, and UTC window.
/// </summary>
public sealed record SlotDataBundle(
    bool ServiceIsActive,
    int ServiceDurationMinutes,
    int ServiceBufferMinutes,
    decimal ServicePrice,
    bool ProviderIsActive,
    bool IsProviderLinked,
    IReadOnlyList<WorkingHour> WorkingHours,
    IReadOnlyList<ExistingAppointmentSlot> ExistingAppointments,
    IReadOnlyList<BlockedTimeSlot> BlockedSlots);

/// <summary>
/// Persistence port for loading slot-calculation inputs without entity tracking.
/// </summary>
public interface ISlotDataStore
{
    Task<SlotDataBundle?> LoadAsync(
        Guid serviceId,
        Guid providerId,
        short dayOfWeek,
        DateTime windowStartUtc,
        DateTime windowEndUtc,
        CancellationToken ct = default);
}
