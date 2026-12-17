using System.Globalization;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Common;

namespace MawidFlow.Application.Appointments;

/// <summary>
/// Queries available staff appointment slots using <see cref="SlotQueryMode.Staff"/> rules
/// and optional reschedule exclusion (<c>FR-038</c>, <c>FR-039</c>).
/// </summary>
public sealed class AdminSlotService(
    ISlotDataStore slotDataStore,
    IStaffAppointmentStore appointmentStore,
    IBusinessSettingsService settingsService,
    ITimeZoneValidator timeZoneValidator,
    SlotCalculationEngine slotCalculationEngine) : IAdminSlotService
{
    public async Task<PublicSlotsResponse> GetAdminSlotsAsync(
        Guid serviceId,
        Guid providerId,
        string date,
        Guid? excludeAppointmentId,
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
        var bundle = await slotDataStore.LoadAsync(
            serviceId,
            providerId,
            (short)parsedDate.DayOfWeek,
            dayStartUtc.AddDays(-1),
            dayStartUtc.AddDays(2),
            ct) ?? throw new DomainException(DomainErrors.NotFound());

        if (!bundle.ProviderIsActive || !bundle.IsProviderLinked)
        {
            throw new DomainException(DomainErrors.ProviderServiceMismatch());
        }

        if (!bundle.ServiceIsActive)
        {
            // Rescheduling an existing appointment is permitted even if its service was later deactivated (FR-039).
            var allowedForReschedule = excludeAppointmentId is { } appointmentId
                && appointmentId != Guid.Empty
                && await appointmentStore.FindAppointmentServiceIdAsync(appointmentId, ct) == serviceId;

            if (!allowedForReschedule)
            {
                throw new DomainException(DomainErrors.ProviderServiceMismatch());
            }
        }

        var slots = slotCalculationEngine.CalculateSlots(new SlotCalculationRequest(
            providerId,
            parsedDate,
            bundle.ServiceDurationMinutes,
            bundle.ServiceBufferMinutes,
            businessTimeZone,
            SlotQueryMode.Staff,
            bundle.WorkingHours,
            bundle.ExistingAppointments,
            bundle.BlockedSlots,
            excludeAppointmentId));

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
