using MawidFlow.Application.Catalog;
using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Catalog;

/// <summary>
/// EF Core persistence store for provider weekly <see cref="WorkingHour"/> intervals.
/// </summary>
public sealed class EfWorkingHoursStore(AppDbContext db) : IWorkingHoursStore
{
    public async Task<IReadOnlyList<WorkingHour>?> GetByProviderAsync(
        Guid providerId,
        CancellationToken ct = default)
    {
        var exists = await db.Providers
            .AsNoTracking()
            .AnyAsync(p => p.Id == providerId, ct);

        if (!exists)
        {
            return null;
        }

        return await db.WorkingHours
            .AsNoTracking()
            .Where(w => w.ProviderId == providerId)
            .OrderBy(w => w.DayOfWeek)
            .ThenBy(w => w.StartTime)
            .ToListAsync(ct);
    }

    public async Task<bool> ReplaceWeekAsync(
        Guid providerId,
        IReadOnlyList<WorkingHour> rows,
        CancellationToken ct = default)
    {
        var exists = await db.Providers
            .AsNoTracking()
            .AnyAsync(p => p.Id == providerId, ct);

        if (!exists)
        {
            return false;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        await db.WorkingHours
            .Where(w => w.ProviderId == providerId)
            .ExecuteDeleteAsync(ct);

        if (rows.Count > 0)
        {
            db.WorkingHours.AddRange(rows);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (PostgresExceptionTranslator.TryTranslate(ex, out var translated))
            {
                throw translated;
            }
        }

        await transaction.CommitAsync(ct);
        return true;
    }
}
