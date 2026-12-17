using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Notifications;

/// <summary>
/// EF Core persistence store backing <see cref="INotificationOutboxService"/> queries,
/// WhatsApp link creation, retention purges, and <see cref="INotificationDispatchStore"/> dispatch state.
/// </summary>
public sealed class EfNotificationOutboxStore(AppDbContext db)
    : INotificationOutboxStore, INotificationDispatchStore
{
    public async Task<WhatsAppAppointmentData?> GetAppointmentForWhatsAppAsync(
        Guid appointmentId,
        CancellationToken ct = default)
    {
        var data = await (
            from a in db.Appointments.AsNoTracking()
            join c in db.Customers.AsNoTracking() on a.CustomerId equals c.Id
            join p in db.Providers.AsNoTracking() on a.ProviderId equals p.Id
            join s in db.Services.AsNoTracking() on a.ServiceId equals s.Id
            where a.Id == appointmentId
            select new WhatsAppAppointmentData(
                a.Id,
                c.Id,
                a.ReferenceCode,
                a.StartUtc,
                a.EndUtc,
                a.PriceSnapshot,
                a.CancellationReason,
                c.FullName,
                c.PhoneNormalized,
                c.PreferredLocale,
                p.NameAr,
                p.NameEn,
                s.NameAr,
                s.NameEn))
            .SingleOrDefaultAsync(ct);

        return data is null
            ? null
            : data with
            {
                StartUtc = EnsureUtc(data.StartUtc),
                EndUtc = EnsureUtc(data.EndUtc)
            };
    }

    public Task AddNotificationAsync(NotificationLog log, CancellationToken ct = default)
    {
        db.NotificationLogs.Add(log);
        return Task.CompletedTask;
    }

    public async Task<NotificationOutboxPage> ListAsync(
        NotificationListQuery query,
        CancellationToken ct = default)
    {
        var filtered =
            from n in db.NotificationLogs.AsNoTracking()
            join a in db.Appointments.AsNoTracking() on n.AppointmentId equals a.Id
            select new { Notification = n, a.ReferenceCode };

        if (query.Channel.HasValue)
        {
            var channel = query.Channel.Value;
            filtered = filtered.Where(x => x.Notification.Channel == channel);
        }

        if (query.Status.HasValue)
        {
            var status = query.Status.Value;
            filtered = filtered.Where(x => x.Notification.Status == status);
        }

        if (query.FromUtc.HasValue)
        {
            var fromUtc = EnsureUtc(query.FromUtc.Value);
            filtered = filtered.Where(x => x.Notification.CreatedAtUtc >= fromUtc);
        }

        if (query.ToUtc.HasValue)
        {
            var toUtc = EnsureUtc(query.ToUtc.Value);
            filtered = filtered.Where(x => x.Notification.CreatedAtUtc <= toUtc);
        }

        var total = await filtered.CountAsync(ct);
        if (total == 0)
        {
            return new NotificationOutboxPage([], 0);
        }

        var skip = (query.Page - 1) * query.PageSize;
        var items = await filtered
            .OrderByDescending(x => x.Notification.CreatedAtUtc)
            .ThenByDescending(x => x.Notification.Id)
            .Skip(skip)
            .Take(query.PageSize)
            .Select(x => new NotificationOutboxItemData(
                x.Notification.Id,
                x.Notification.AppointmentId,
                x.ReferenceCode,
                x.Notification.Channel,
                x.Notification.TemplateKey,
                x.Notification.Recipient,
                x.Notification.Status,
                x.Notification.AttemptCount,
                x.Notification.LastError,
                x.Notification.CreatedAtUtc,
                x.Notification.SentAtUtc,
                x.Notification.Body))
            .ToListAsync(ct);

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            if (item.CreatedAtUtc.Kind != DateTimeKind.Utc ||
                (item.SentAtUtc.HasValue && item.SentAtUtc.Value.Kind != DateTimeKind.Utc))
            {
                items[i] = item with
                {
                    CreatedAtUtc = EnsureUtc(item.CreatedAtUtc),
                    SentAtUtc = item.SentAtUtc.HasValue ? EnsureUtc(item.SentAtUtc.Value) : null
                };
            }
        }

        return new NotificationOutboxPage(items, total);
    }

    public async Task<NotificationOutboxRecord?> GetForUpdateAsync(
        Guid id,
        CancellationToken ct = default)
    {
        var row = await (
            from n in db.NotificationLogs
            join a in db.Appointments on n.AppointmentId equals a.Id
            where n.Id == id
            select new { Log = n, a.ReferenceCode })
            .SingleOrDefaultAsync(ct);

        return row is null
            ? null
            : new NotificationOutboxRecord(row.Log, row.ReferenceCode);
    }

    public async Task<IReadOnlyList<Guid>> LoadDuePendingEmailIdsAsync(
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        var utcNow = EnsureUtc(nowUtc);
        return await db.NotificationLogs
            .AsNoTracking()
            .Where(n =>
                n.Channel == NotificationChannel.Email
                && n.Status == NotificationStatus.Pending
                && (n.NextAttemptAtUtc == null || n.NextAttemptAtUtc <= utcNow))
            .OrderBy(n => n.CreatedAtUtc)
            .Select(n => n.Id)
            .ToListAsync(ct);
    }

    public async Task<(int PurgedLogs, int PurgedRefreshTokens)> PurgeExpiredAsync(
        DateTime nowUtc,
        CancellationToken ct = default)
    {
        var utcNow = EnsureUtc(nowUtc);
        var notificationCutoffUtc = utcNow.AddDays(-90);
        var refreshTokenCutoffUtc = utcNow.AddDays(-30);

        var purgedLogs = await db.NotificationLogs
            .Where(n => n.CreatedAtUtc < notificationCutoffUtc)
            .ExecuteDeleteAsync(ct);

        var purgedRefreshTokens = await db.RefreshTokens
            .Where(t => t.ExpiresAtUtc < refreshTokenCutoffUtc)
            .ExecuteDeleteAsync(ct);

        return (purgedLogs, purgedRefreshTokens);
    }

    public Task<NotificationLog?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
        db.NotificationLogs.SingleOrDefaultAsync(n => n.Id == id, ct);

    public Task<int> CountSentEmailsForUtcDayAsync(
        DateTime utcDayStart,
        DateTime nextUtcDayStart,
        CancellationToken ct = default)
    {
        var start = EnsureUtc(utcDayStart);
        var end = EnsureUtc(nextUtcDayStart);

        return db.NotificationLogs
            .AsNoTracking()
            .CountAsync(
                n => n.Status == NotificationStatus.Sent
                     && n.Channel == NotificationChannel.Email
                     && n.SentAtUtc >= start
                     && n.SentAtUtc < end,
                ct);
    }

    public Task SaveChangesAsync(CancellationToken ct = default) =>
        db.SaveChangesAsync(ct);

    private static DateTime EnsureUtc(DateTime value) =>
        value.Kind == DateTimeKind.Utc
            ? value
            : DateTime.SpecifyKind(value, DateTimeKind.Utc);
}
