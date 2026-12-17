using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Notifications;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.ValueRules;
using MawidFlow.Infrastructure.Health;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Notifications;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.Infrastructure.Persistence.Interceptors;
using MawidFlow.Infrastructure.Time;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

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
        services.AddScoped<IRefreshTokenStore, EfRefreshTokenStore>();
        services.AddHostedService<NonDemoAdminBootstrapper>();

        services.AddSingleton<ITimeZoneValidator, TimeZoneStartupValidator>();
        services.AddSingleton<IReferenceCodeGenerator, ReferenceCodeGenerator>();
        services.AddSingleton<ITemplateRenderer, TemplateRenderer>();
        services.AddSingleton(sp => new SlotCalculationEngine(
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Options.IOptions<MawidFlowOptions>>().Value));
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

        return services;
    }
}
