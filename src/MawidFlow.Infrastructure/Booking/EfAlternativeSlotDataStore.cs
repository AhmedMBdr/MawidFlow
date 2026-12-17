using MawidFlow.Application.Booking;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Booking;

/// <summary>
/// Read-only EF Core store batch-loading schedule data for <see cref="IAlternativeSlotFinder"/>
/// in a fixed query count without N+1 loops.
/// </summary>
public sealed class EfAlternativeSlotDataStore(AppDbContext db) : IAlternativeSlotDataStore
{
    public async Task<AlternativeSlotScheduleData?> LoadForAlternativesAsync(
        Guid serviceId,
        Guid requestedProviderId,
        short dayOfWeek,
        DateTime windowStartUtc,
        DateTime windowEndUtc,
        bool allowInactiveService = false,
        CancellationToken ct = default)
    {
        var service = await db.Services
            .AsNoTracking()
            .Where(s => s.Id == serviceId)
            .Select(s => new { s.IsActive, s.DurationMinutes, s.BufferMinutes })
            .SingleOrDefaultAsync(ct);

        if (service is null || (!allowInactiveService && !service.IsActive))
        {
            return null;
        }

        var providers = await db.Providers
            .AsNoTracking()
            .Where(p =>
                p.IsActive
                && (db.ProviderServices.Any(ps => ps.ProviderId == p.Id && ps.ServiceId == serviceId)
                    || p.Id == requestedProviderId))
            .OrderBy(p => p.DisplayOrder)
            .ThenBy(p => p.NameEn)
            .Select(p => new { p.Id, p.NameAr, p.NameEn })
            .ToListAsync(ct);

        if (providers.Count == 0)
        {
            return new AlternativeSlotScheduleData(service.DurationMinutes, service.BufferMinutes, [], []);
        }

        var providerIds = providers.Select(p => p.Id).ToArray();
        var utcWindowStart = EnsureUtc(windowStartUtc);
        var utcWindowEnd = EnsureUtc(windowEndUtc);

        var workingHours = await db.WorkingHours
            .AsNoTracking()
            .Where(w => providerIds.Contains(w.ProviderId) && w.DayOfWeek == dayOfWeek)
            .OrderBy(w => w.StartTime)
            .ToListAsync(ct);

        var appointments = await db.Appointments
            .AsNoTracking()
            .Where(a =>
                providerIds.Contains(a.ProviderId)
                && a.Status != AppointmentStatus.Cancelled
                && a.Status != AppointmentStatus.NoShow
                && a.StartUtc < utcWindowEnd
                && a.BufferEndUtc > utcWindowStart)
            .Select(a => new
            {
                a.ProviderId,
                a.Id,
                a.StartUtc,
                a.BufferEndUtc,
                a.Status
            })
            .ToListAsync(ct);

        var blockedSlots = await db.BlockedTimeSlots
            .AsNoTracking()
            .Where(b =>
                b.StartUtc < utcWindowEnd
                && b.EndUtc > utcWindowStart
                && (b.ProviderId == null || (b.ProviderId.HasValue && providerIds.Contains(b.ProviderId.Value))))
            .OrderBy(b => b.StartUtc)
            .Select(b => new BlockedTimeSlot
            {
                Id = b.Id,
                ProviderId = b.ProviderId,
                StartUtc = b.StartUtc,
                EndUtc = b.EndUtc
            })
            .ToListAsync(ct);

        foreach (var block in blockedSlots)
        {
            block.StartUtc = EnsureUtc(block.StartUtc);
            block.EndUtc = EnsureUtc(block.EndUtc);
        }

        var workingHoursByProvider = workingHours.ToLookup(w => w.ProviderId);
        var appointmentsByProvider = appointments.ToLookup(
            a => a.ProviderId,
            a => new ExistingAppointmentSlot(
                a.Id,
                EnsureUtc(a.StartUtc),
                EnsureUtc(a.BufferEndUtc),
                a.Status));

        var providerSchedules = new AlternativeProviderSchedule[providers.Count];
        for (var i = 0; i < providers.Count; i++)
        {
            var provider = providers[i];
            providerSchedules[i] = new AlternativeProviderSchedule(
                provider.Id,
                provider.NameAr,
                provider.NameEn,
                workingHoursByProvider[provider.Id].ToArray(),
                appointmentsByProvider[provider.Id].ToArray());
        }

        return new AlternativeSlotScheduleData(
            service.DurationMinutes,
            service.BufferMinutes,
            providerSchedules,
            blockedSlots);
    }

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
