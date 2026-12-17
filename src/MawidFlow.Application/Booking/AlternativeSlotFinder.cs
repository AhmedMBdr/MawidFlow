using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Booking;

/// <summary>
/// Finds ordered alternative appointment slots on <c>409 slot-conflict</c> (UC-02).
/// </summary>
public interface IAlternativeSlotFinder
{
    Task<IReadOnlyList<SlotAlternative>> FindAlternativesAsync(
        Guid serviceId,
        Guid requestedProviderId,
        DateTime requestedStartUtc,
        TimeZoneInfo businessTimeZone,
        SlotQueryMode mode,
        Guid? excludeAppointmentId = null,
        bool allowInactiveService = false,
        CancellationToken ct = default);
}

/// <summary>
/// Ranks same-day same-provider slots by proximity (tie-breaking earlier start time),
/// followed by other active linked providers free at the exact requested time.
/// </summary>
public sealed class AlternativeSlotFinder(
    IAlternativeSlotDataStore dataStore,
    SlotCalculationEngine slotEngine,
    MawidFlowOptions options) : IAlternativeSlotFinder
{
    public async Task<IReadOnlyList<SlotAlternative>> FindAlternativesAsync(
        Guid serviceId,
        Guid requestedProviderId,
        DateTime requestedStartUtc,
        TimeZoneInfo businessTimeZone,
        SlotQueryMode mode,
        Guid? excludeAppointmentId = null,
        bool allowInactiveService = false,
        CancellationToken ct = default)
    {
        var max = Math.Max(0, options.AlternativeSlotsMax);
        if (max == 0)
        {
            return [];
        }

        var utcRequestedStart = requestedStartUtc.Kind == DateTimeKind.Local
            ? requestedStartUtc.ToUniversalTime()
            : requestedStartUtc;

        var date = BusinessTimeConverter.ToBusinessLocalDate(utcRequestedStart, businessTimeZone);
        var dayStartUtc = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);

        var data = await dataStore.LoadForAlternativesAsync(
            serviceId,
            requestedProviderId,
            (short)date.DayOfWeek,
            dayStartUtc.AddDays(-1),
            dayStartUtc.AddDays(2),
            allowInactiveService,
            ct);

        if (data is null || data.Providers.Count == 0)
        {
            return [];
        }

        var alternatives = new List<SlotAlternative>(max);

        var requestedProvider = data.Providers.FirstOrDefault(p => p.ProviderId == requestedProviderId);
        if (requestedProvider is not null)
        {
            var sameProviderSlots = slotEngine.CalculateSlots(new SlotCalculationRequest(
                requestedProvider.ProviderId,
                date,
                data.ServiceDurationMinutes,
                data.ServiceBufferMinutes,
                businessTimeZone,
                mode,
                requestedProvider.WorkingHours,
                requestedProvider.ExistingAppointments,
                data.BlockedSlots,
                excludeAppointmentId));

            foreach (var slot in sameProviderSlots
                         .Where(s => s.StartUtc != utcRequestedStart)
                         .OrderBy(s => Math.Abs((s.StartUtc - utcRequestedStart).Ticks))
                         .ThenBy(s => s.StartUtc)
                         .Take(max))
            {
                alternatives.Add(new SlotAlternative(
                    requestedProvider.ProviderId,
                    requestedProvider.NameAr,
                    requestedProvider.NameEn,
                    slot.StartUtc,
                    slot.EndUtc));
            }
        }

        if (alternatives.Count < max)
        {
            foreach (var other in data.Providers)
            {
                if (other.ProviderId == requestedProviderId)
                {
                    continue;
                }

                if (alternatives.Count >= max)
                {
                    break;
                }

                var otherSlots = slotEngine.CalculateSlots(new SlotCalculationRequest(
                    other.ProviderId,
                    date,
                    data.ServiceDurationMinutes,
                    data.ServiceBufferMinutes,
                    businessTimeZone,
                    mode,
                    other.WorkingHours,
                    other.ExistingAppointments,
                    data.BlockedSlots,
                    excludeAppointmentId));

                var exactMatch = otherSlots.FirstOrDefault(s => s.StartUtc == utcRequestedStart);
                if (exactMatch is not null)
                {
                    alternatives.Add(new SlotAlternative(
                        other.ProviderId,
                        other.NameAr,
                        other.NameEn,
                        exactMatch.StartUtc,
                        exactMatch.EndUtc));
                }
            }
        }

        return alternatives;
    }
}
