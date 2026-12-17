using MawidFlow.Application.Appointments;
using MawidFlow.Application.Booking;
using MawidFlow.Application.Catalog;
using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Customers;
using MawidFlow.Application.Demo;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Notifications;
using MawidFlow.Application.Scheduling;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.ValueRules;
using MawidFlow.Infrastructure.Appointments;
using MawidFlow.Infrastructure.Booking;
using MawidFlow.Infrastructure.Catalog;
using MawidFlow.Infrastructure.Customers;
using MawidFlow.Infrastructure.Demo;
using MawidFlow.Infrastructure.Health;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Notifications;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.Infrastructure.Persistence.Interceptors;
using MawidFlow.Infrastructure.Scheduling;
using MawidFlow.Infrastructure.Settings;
using MawidFlow.Infrastructure.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace MawidFlow.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<SlowTransactionInterceptor>();

        var connectionString = configuration.GetConnectionString("Default");
        services.AddDbContext<AppDbContext>((sp, options) =>
        {
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName));
            options.AddInterceptors(sp.GetRequiredService<SlowTransactionInterceptor>());
        });

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

        services.AddScoped<IStaffAccountService, IdentityStaffAccountService>();
        services.AddScoped<IStaffUserStore, IdentityStaffUserStore>();
        services.AddScoped<IStaffUserService, StaffUserService>();
        services.AddScoped<IRefreshTokenStore, EfRefreshTokenStore>();
        services.AddHostedService<NonDemoAdminBootstrapper>();

        services.AddSingleton<IDemoResetState, DemoResetState>();
        services.AddScoped<IDemoSeeder, DemoSeeder>();
        services.AddScoped<IDemoService, DemoService>();
        services.AddHostedService<DemoSeederHostedService>();

        services.AddMemoryCache();
        services.AddSingleton<IBusinessSettingsCache, MemoryBusinessSettingsCache>();
        services.AddScoped<IBusinessSettingsStore, EfBusinessSettingsStore>();
        services.AddScoped<IBusinessSettingsService, BusinessSettingsService>();

        services.AddScoped<IServiceStore, EfServiceStore>();
        services.AddScoped<IServiceCatalogService, ServiceCatalogService>();
        services.AddScoped<IProviderStore, EfProviderStore>();
        services.AddScoped<IProviderCatalogService, ProviderCatalogService>();
        services.AddScoped<IWorkingHoursStore, EfWorkingHoursStore>();
        services.AddScoped<IWorkingHoursService, WorkingHoursService>();
        services.AddScoped<IBlockedSlotStore, EfBlockedSlotStore>();
        services.AddScoped<IBlockedSlotService, BlockedSlotService>();

        services.Configure<ResendOptions>(configuration.GetSection(ResendOptions.SectionName));
        services.TryAddSingleton(sp => sp.GetRequiredService<IOptions<MawidFlowOptions>>().Value);

        services.AddSingleton<ITimeZoneValidator, TimeZoneStartupValidator>();
        services.AddSingleton<IReferenceCodeGenerator, ReferenceCodeGenerator>();
        services.AddSingleton<ITemplateRenderer, TemplateRenderer>();
        services.AddSingleton(sp => new SlotCalculationEngine(
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<IOptions<MawidFlowOptions>>().Value));
        services.AddScoped<ISlotDataStore, EfSlotDataStore>();
        services.AddScoped<IPublicSlotService, PublicSlotService>();

        services.AddSingleton<IBookingIdempotencyStore, MemoryBookingIdempotencyStore>();
        services.AddSingleton<IManageLookupLockoutStore, MemoryManageLookupLockoutStore>();
        services.AddScoped<IAlternativeSlotDataStore, EfAlternativeSlotDataStore>();
        services.AddScoped<IAlternativeSlotFinder, AlternativeSlotFinder>();
        services.AddScoped<IPublicBookingStore, EfPublicBookingStore>();
        services.AddScoped<IPublicBookingService, PublicBookingService>();

        services.AddScoped<IStaffAppointmentStore, EfStaffAppointmentStore>();
        services.AddScoped<IAdminSlotService, AdminSlotService>();
        services.AddScoped<IStaffAppointmentService, StaffAppointmentService>();

        services.AddScoped<ICustomerStore, EfCustomerStore>();
        services.AddScoped<ICustomerService, CustomerService>();

        services.AddSingleton<ChannelNotificationQueue>();
        services.AddSingleton<INotificationQueue>(sp => sp.GetRequiredService<ChannelNotificationQueue>());
        services.AddSingleton<INotificationQueueReader>(sp => sp.GetRequiredService<ChannelNotificationQueue>());
        services.AddScoped<INotificationOutboxStore, EfNotificationOutboxStore>();
        services.AddScoped<INotificationDispatchStore, EfNotificationOutboxStore>();
        services.AddScoped<INotificationOutboxService, NotificationOutboxService>();
        services.AddScoped<INotificationDispatchProcessor, NotificationDispatchProcessor>();
        services.AddHttpClient<IEmailSender, ResendEmailSender>((sp, client) =>
        {
            var opts = sp.GetRequiredService<IOptions<ResendOptions>>().Value;
            client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(opts.BaseUrl) ? "https://api.resend.com/" : opts.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddHostedService<NotificationDispatcher>();

        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

        return services;
    }
}
