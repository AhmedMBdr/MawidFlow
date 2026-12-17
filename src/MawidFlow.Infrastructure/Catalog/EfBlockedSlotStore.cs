using MawidFlow.Application.Catalog;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Catalog;

/// <summary>
/// EF Core persistence store for <see cref="BlockedTimeSlot"/> records with active-appointment overlap checks.
/// </summary>
public sealed class EfBlockedSlotStore(
    AppDbContext db,
    TimeProvider timeProvider) : IBlockedSlotStore
{
    public async Task<IReadOnlyList<BlockedSlotResponse>> ListAsync(
        DateTime fromUtc,
        DateTime toUtc,
        Guid? providerId,
        CancellationToken ct = default)
    {
        var query = db.BlockedTimeSlots
            .AsNoTracking()
            .Where(b => b.StartUtc < toUtc && b.EndUtc > fromUtc);

        if (providerId.HasValue)
        {
            query = query.Where(b => b.ProviderId == providerId.Value);
        }

        var rows = await query
            .OrderBy(b => b.StartUtc)
            .ThenBy(b => b.Id)
            .Select(b => new BlockedSlotResponse(
                b.Id,
                b.ProviderId,
                b.StartUtc,
                b.EndUtc,
                b.Reason))
            .ToListAsync(ct);

        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.StartUtc.Kind != DateTimeKind.Utc || row.EndUtc.Kind != DateTimeKind.Utc)
            {
                rows[i] = row with
                {
                    StartUtc = EnsureUtc(row.StartUtc),
                    EndUtc = EnsureUtc(row.EndUtc)
                };
            }
        }

        return rows;
    }

    public async Task<BlockedSlotResponse> CreateAsync(
        Guid? providerId,
        DateTime startUtc,
        DateTime endUtc,
        string? reason,
        CancellationToken ct = default)
    {
        if (providerId.HasValue)
        {
            var providerExists = await db.Providers
                .AsNoTracking()
                .AnyAsync(p => p.Id == providerId.Value, ct);

            if (!providerExists)
            {
                throw new DomainException(DomainErrors.NotFound());
            }
        }

        var utcStart = EnsureUtc(startUtc);
        var utcEnd = EnsureUtc(endUtc);

        var conflictQuery = db.Appointments
            .AsNoTracking()
            .Where(a =>
                a.Status != AppointmentStatus.Cancelled
                && a.Status != AppointmentStatus.NoShow
                && a.StartUtc < utcEnd
                && a.BufferEndUtc > utcStart);

        if (providerId.HasValue)
        {
            conflictQuery = conflictQuery.Where(a => a.ProviderId == providerId.Value);
        }

        var conflicts = await conflictQuery
            .OrderBy(a => a.StartUtc)
            .Select(a => new AppointmentConflict(a.Id, a.ReferenceCode, a.StartUtc))
            .ToListAsync(ct);

        if (conflicts.Count > 0)
        {
            for (var i = 0; i < conflicts.Count; i++)
            {
                if (conflicts[i].StartUtc.Kind != DateTimeKind.Utc)
                {
                    conflicts[i] = conflicts[i] with { StartUtc = EnsureUtc(conflicts[i].StartUtc) };
                }
            }

            throw new DomainException(DomainErrors.BlockOverlapsAppointments(conflicts));
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        // PostgreSQL timestamptz stores microsecond precision (10 ticks = 1 us).
        var createdAtUtc = new DateTime(now.Ticks - (now.Ticks % 10), DateTimeKind.Utc);

        var entity = new BlockedTimeSlot
        {
            Id = EntityId.New(),
            ProviderId = providerId,
            StartUtc = utcStart,
            EndUtc = utcEnd,
            Reason = reason,
            CreatedAtUtc = createdAtUtc
        };

        db.BlockedTimeSlots.Add(entity);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
        {
            throw translated;
        }

        return new BlockedSlotResponse(
            entity.Id,
            entity.ProviderId,
            entity.StartUtc,
            entity.EndUtc,
            entity.Reason);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken ct = default)
    {
        var deleted = await db.BlockedTimeSlots
            .Where(b => b.Id == id)
            .ExecuteDeleteAsync(ct);

        return deleted > 0;
    }

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
