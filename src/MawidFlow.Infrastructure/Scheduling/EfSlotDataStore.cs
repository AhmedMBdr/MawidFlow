using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Scheduling;

/// <summary>
/// EF Core implementation of <see cref="ISlotDataStore"/> using narrow <c>AsNoTracking()</c> projections
/// and index-compatible range predicates.
/// </summary>
public sealed class EfSlotDataStore(AppDbContext db) : ISlotDataStore
{
    public async Task<SlotDataBundle?> LoadAsync(
        Guid serviceId,
        Guid providerId,
        short dayOfWeek,
        DateTime windowStartUtc,
        DateTime windowEndUtc,
        CancellationToken ct = default)
    {
        var service = await db.Services
            .AsNoTracking()
            .Where(s => s.Id == serviceId)
            .Select(s => new { s.IsActive, s.DurationMinutes, s.BufferMinutes, s.Price })
            .SingleOrDefaultAsync(ct);

        if (service is null)
        {
            return null;
        }

        var provider = await db.Providers
            .AsNoTracking()
            .Where(p => p.Id == providerId)
            .Select(p => new { p.IsActive })
            .SingleOrDefaultAsync(ct);

        if (provider is null)
        {
            return null;
        }

        var isLinked = await db.ProviderServices
            .AsNoTracking()
            .AnyAsync(ps => ps.ProviderId == providerId && ps.ServiceId == serviceId, ct);

        var workingHours = await db.WorkingHours
            .AsNoTracking()
            .Where(w => w.ProviderId == providerId && w.DayOfWeek == dayOfWeek)
            .OrderBy(w => w.StartTime)
            .ToListAsync(ct);

        var utcWindowStart = EnsureUtc(windowStartUtc);
        var utcWindowEnd = EnsureUtc(windowEndUtc);

        var existingAppointments = await db.Appointments
            .AsNoTracking()
            .Where(a =>
                a.ProviderId == providerId
                && a.Status != AppointmentStatus.Cancelled
                && a.Status != AppointmentStatus.NoShow
                && a.StartUtc < utcWindowEnd
                && a.BufferEndUtc > utcWindowStart)
            .Select(a => new ExistingAppointmentSlot(
                a.Id,
                a.StartUtc,
                a.BufferEndUtc,
                a.Status))
            .ToListAsync(ct);

        for (var i = 0; i < existingAppointments.Count; i++)
        {
            var appt = existingAppointments[i];
            if (appt.StartUtc.Kind != DateTimeKind.Utc || appt.BufferEndUtc.Kind != DateTimeKind.Utc)
            {
                existingAppointments[i] = appt with
                {
                    StartUtc = EnsureUtc(appt.StartUtc),
                    BufferEndUtc = EnsureUtc(appt.BufferEndUtc)
                };
            }
        }

        var blockedSlots = await db.BlockedTimeSlots
            .AsNoTracking()
            .Where(b =>
                b.StartUtc < utcWindowEnd
                && b.EndUtc > utcWindowStart
                && (b.ProviderId == null || b.ProviderId == providerId))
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

        return new SlotDataBundle(
            service.IsActive,
            service.DurationMinutes,
            service.BufferMinutes,
            service.Price,
            provider.IsActive,
            isLinked,
            workingHours,
            existingAppointments,
            blockedSlots);
    }

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
