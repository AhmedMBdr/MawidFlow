using System.Globalization;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Scheduling;

/// <summary>
/// Computes available public appointment slots using cached business settings,
/// read-only schedule data, and <see cref="SlotCalculationEngine"/>.
/// </summary>
public sealed class PublicSlotService(
    ISlotDataStore slotDataStore,
    IBusinessSettingsService settingsService,
    ITimeZoneValidator timeZoneValidator,
    SlotCalculationEngine slotCalculationEngine) : IPublicSlotService
{
    public async Task<PublicSlotsResponse> GetPublicSlotsAsync(
        Guid serviceId,
        Guid providerId,
        string date,
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            throw new DomainException(DomainErrors.ValidationFailed(
                new Dictionary<string, string[]> { ["date"] = ["DATE_FORMAT_INVALID"] }));
        }

        var settings = await settingsService.GetCurrentAsync(ct);
        var businessTimeZone = timeZoneValidator.ResolveOrThrow(settings.TimeZoneId);

        var dayStartUtc = parsedDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var windowStartUtc = dayStartUtc.AddDays(-1);
        var windowEndUtc = dayStartUtc.AddDays(2);

        var bundle = await slotDataStore.LoadAsync(
            serviceId,
            providerId,
            (short)parsedDate.DayOfWeek,
            windowStartUtc,
            windowEndUtc,
            ct);

        if (bundle is null)
        {
            throw new DomainException(DomainErrors.NotFound());
        }

        if (!bundle.ServiceIsActive || !bundle.ProviderIsActive || !bundle.IsProviderLinked)
        {
            throw new DomainException(DomainErrors.ProviderServiceMismatch());
        }

        var slots = slotCalculationEngine.CalculateSlots(new SlotCalculationRequest(
            providerId,
            parsedDate,
            bundle.ServiceDurationMinutes,
            bundle.ServiceBufferMinutes,
            businessTimeZone,
            SlotQueryMode.Public,
            bundle.WorkingHours,
            bundle.ExistingAppointments,
            bundle.BlockedSlots));

        var items = new PublicSlotItem[slots.Count];
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            items[i] = new PublicSlotItem(EnsureUtc(slot.StartUtc), EnsureUtc(slot.EndUtc));
        }

        return new PublicSlotsResponse(
            parsedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            settings.TimeZoneId,
            items);
    }

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
