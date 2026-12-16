using MawidFlow.Application.Common.Ports;
using MawidFlow.Domain.Entities;
using MawidFlow.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace MawidFlow.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IAppDbContext
{
    public DbSet<BusinessSettings> BusinessSettings => Set<BusinessSettings>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Provider> Providers => Set<Provider>();
    public DbSet<Service> Services => Set<Service>();
    public DbSet<ProviderService> ProviderServices => Set<ProviderService>();
    public DbSet<WorkingHour> WorkingHours => Set<WorkingHour>();
    public DbSet<BlockedTimeSlot> BlockedTimeSlots => Set<BlockedTimeSlot>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Appointment> Appointments => Set<Appointment>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    IQueryable<BusinessSettings> IAppDbContext.BusinessSettings => BusinessSettings;
    IQueryable<RefreshToken> IAppDbContext.RefreshTokens => RefreshTokens;
    IQueryable<Provider> IAppDbContext.Providers => Providers;
    IQueryable<Service> IAppDbContext.Services => Services;
    IQueryable<ProviderService> IAppDbContext.ProviderServices => ProviderServices;
    IQueryable<WorkingHour> IAppDbContext.WorkingHours => WorkingHours;
    IQueryable<BlockedTimeSlot> IAppDbContext.BlockedTimeSlots => BlockedTimeSlots;
    IQueryable<Customer> IAppDbContext.Customers => Customers;
    IQueryable<Appointment> IAppDbContext.Appointments => Appointments;
    IQueryable<NotificationLog> IAppDbContext.NotificationLogs => NotificationLogs;

    void IAppDbContext.Add<TEntity>(TEntity entity) => base.Add(entity);
    void IAppDbContext.Remove<TEntity>(TEntity entity) => base.Remove(entity);

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.HasPostgresExtension("btree_gist");
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        builder.Entity<IdentityRole<Guid>>().HasData(
            new IdentityRole<Guid>
            {
                Id = RoleIds.Admin,
                Name = "Admin",
                NormalizedName = "ADMIN",
                ConcurrencyStamp = "01900000-0000-7000-8000-000000000001"
            },
            new IdentityRole<Guid>
            {
                Id = RoleIds.Receptionist,
                Name = "Receptionist",
                NormalizedName = "RECEPTIONIST",
                ConcurrencyStamp = "01900000-0000-7000-8000-000000000002"
            },
            new IdentityRole<Guid>
            {
                Id = RoleIds.Provider,
                Name = "Provider",
                NormalizedName = "PROVIDER",
                ConcurrencyStamp = "01900000-0000-7000-8000-000000000003"
            });
    }
}
