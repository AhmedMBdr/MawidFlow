using MawidFlow.Application.Common.Options;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;

namespace MawidFlow.Application.Scheduling;

public sealed class SlotCalculationEngine(TimeProvider timeProvider, MawidFlowOptions options)
{
    public IReadOnlyList<AvailableSlot> CalculateSlots(SlotCalculationRequest request)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var businessToday = BusinessTimeConverter.ToBusinessLocalDate(nowUtc, request.BusinessTimeZone);

        DateTime earliestAllowedStartUtc;
        DateOnly minDate;
        DateOnly maxDate;

        if (request.Mode == SlotQueryMode.Public)
        {
            earliestAllowedStartUtc = nowUtc.AddMinutes(options.PublicMinLeadMinutes);
            minDate = businessToday;
            maxDate = businessToday.AddDays(options.PublicHorizonDays);
        }
        else
        {
            earliestAllowedStartUtc = nowUtc.AddMinutes(-options.WalkInBackdateMinutes);
            minDate = BusinessTimeConverter.ToBusinessLocalDate(earliestAllowedStartUtc, request.BusinessTimeZone);
            maxDate = businessToday.AddDays(options.StaffHorizonDays);
        }

        if (request.Date < minDate || request.Date > maxDate)
        {
            throw new DomainException(DomainErrors.SlotUnavailable("Requested date is outside the booking horizon."));
        }

        var targetDayOfWeek = (short)request.Date.DayOfWeek;
        var shifts = request.WorkingHours
            .Where(wh => wh.ProviderId == request.ProviderId && wh.DayOfWeek == targetDayOfWeek)
            .OrderBy(wh => wh.StartTime)
            .ToArray();

        if (shifts.Length == 0)
        {
            return [];
        }

        var activeAppointments = request.ExistingAppointments
            .Where(a => a.Status is not AppointmentStatus.Cancelled and not AppointmentStatus.NoShow
                        && a.Id != request.ExcludeAppointmentId)
            .ToArray();

        var relevantBlocks = request.BlockedSlots
            .Where(b => b.ProviderId is null || b.ProviderId.Value == request.ProviderId)
            .ToArray();

        var duration = TimeSpan.FromMinutes(request.ServiceDurationMinutes);
        var buffer = TimeSpan.FromMinutes(request.ServiceBufferMinutes);
        var step = TimeSpan.FromMinutes(options.SlotStepMinutes);

        var result = new List<AvailableSlot>();

        foreach (var shift in shifts)
        {
            var shiftStartUtc = BusinessTimeConverter.ConvertLocalToUtc(request.Date, shift.StartTime, request.BusinessTimeZone);
            var shiftEndUtc = BusinessTimeConverter.ConvertLocalToUtc(request.Date, shift.EndTime, request.BusinessTimeZone);

            for (var candidateStartUtc = shiftStartUtc;
                 candidateStartUtc + duration <= shiftEndUtc;
                 candidateStartUtc += step)
            {
                if (candidateStartUtc < earliestAllowedStartUtc)
                {
                    continue;
                }

                var candidateEndUtc = candidateStartUtc + duration;
                var candidateBufferEndUtc = candidateEndUtc + buffer;

                if (OverlapsAny(candidateStartUtc, candidateBufferEndUtc, activeAppointments, relevantBlocks))
                {
                    continue;
                }

                result.Add(new AvailableSlot(candidateStartUtc, candidateEndUtc));
            }
        }

        return result;
    }

    public AvailableSlot ValidateSlot(SlotValidationRequest request)
    {
        if (request.StartUtc.Kind != DateTimeKind.Utc)
        {
            throw new DomainException(DomainErrors.SlotUnavailable("Start time must be in UTC."));
        }

        var date = BusinessTimeConverter.ToBusinessLocalDate(request.StartUtc, request.BusinessTimeZone);
        var slots = CalculateSlots(new SlotCalculationRequest(
            request.ProviderId,
            date,
            request.ServiceDurationMinutes,
            request.ServiceBufferMinutes,
            request.BusinessTimeZone,
            request.Mode,
            request.WorkingHours,
            request.ExistingAppointments,
            request.BlockedSlots,
            request.ExcludeAppointmentId));

        return slots.FirstOrDefault(s => s.StartUtc == request.StartUtc)
            ?? throw new DomainException(DomainErrors.SlotUnavailable());
    }

    private static bool OverlapsAny(
        DateTime candidateStartUtc,
        DateTime candidateBufferEndUtc,
        ExistingAppointmentSlot[] activeAppointments,
        BlockedTimeSlot[] relevantBlocks)
    {
        foreach (var appointment in activeAppointments)
        {
            if (candidateStartUtc < appointment.BufferEndUtc && candidateBufferEndUtc > appointment.StartUtc)
            {
                return true;
            }
        }

        foreach (var block in relevantBlocks)
        {
            if (candidateStartUtc < block.EndUtc && candidateBufferEndUtc > block.StartUtc)
            {
                return true;
            }
        }

        return false;
    }
}
