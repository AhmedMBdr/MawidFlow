using MawidFlow.Domain.Entities;

namespace MawidFlow.Application.Common.Ports;

public interface IAppDbContext
{
    IQueryable<BusinessSettings> BusinessSettings { get; }
    IQueryable<RefreshToken> RefreshTokens { get; }
    IQueryable<Provider> Providers { get; }
    IQueryable<Service> Services { get; }
    IQueryable<ProviderService> ProviderServices { get; }
    IQueryable<WorkingHour> WorkingHours { get; }
    IQueryable<BlockedTimeSlot> BlockedTimeSlots { get; }
    IQueryable<Customer> Customers { get; }
    IQueryable<Appointment> Appointments { get; }
    IQueryable<NotificationLog> NotificationLogs { get; }

    void Add<TEntity>(TEntity entity) where TEntity : class;
    void Remove<TEntity>(TEntity entity) where TEntity : class;
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
