using System.Linq.Expressions;
using System.Net;
using System.Text.Json;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Scheduling;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Domain.ValueRules;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.BookingAndNotifications;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace MawidFlow.IntegrationTests.ConcurrencyAndStaffOps;

public static class StaffOpsTestData
{
    public static readonly TimeZoneInfo CairoTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

    private static int _phoneCounter = 5000000;
    private static int _refCounter = 5000;

    public static JsonSerializerOptions JsonOptions => CatalogTestData.JsonOptions;

    public static HttpClient CreateClient(MawidFlowWebApplicationFactory factory) =>
        CatalogTestData.CreateClient(factory);

    public static DateTime CairoLocalToUtc(int year, int month, int day, int hour, int minute = 0) =>
        BusinessTimeConverter.ConvertLocalToUtc(new DateOnly(year, month, day), new TimeOnly(hour, minute), CairoTimeZone);

    public static async Task ResetDatabaseAsync(PostgresTestFixture fixture)
    {
        await BookingTestData.ResetDatabaseAsync(fixture);
        await using var db = fixture.CreateDbContext();
        await db.RefreshTokens.ExecuteDeleteAsync();
        await db.Users.ExecuteDeleteAsync();
    }

    public static MawidFlowWebApplicationFactory CreateFactory(
        PostgresTestFixture fixture,
        AdjustableTimeProvider? time = null,
        StubEmailSender? emailSender = null,
        PreCommitFailTransactionInterceptor? preCommitInterceptor = null,
        IReferenceCodeGenerator? refGen = null,
        Action<IServiceCollection>? configureExtraServices = null,
        IReadOnlyDictionary<string, string?>? extraSettings = null)
    {
        var clock = time ?? new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 21, 8, 0, 0, TimeSpan.Zero));
        var sender = emailSender ?? new StubEmailSender();

        var settings = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["MawidFlow:Demo:Enabled"] = "false",
            ["Bootstrap:AdminEmail"] = "bootstrap-admin@mawidflow.test",
            ["Bootstrap:AdminPassword"] = "BootstrapAdmin123!",
            ["RateLimiting:Enabled"] = "false"
        };

        if (extraSettings is not null)
        {
            foreach (var (key, value) in extraSettings)
            {
                settings[key] = value;
            }
        }

        return new MawidFlowWebApplicationFactory(
            fixture.ConnectionString,
            settings: settings,
            configureServices: services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);

                // Keep JWT lifetime checks aligned with the injected test clock when tests simulate future/past dates.
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.TimeProvider = clock;
                    options.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, parameters) =>
                    {
                        var now = clock.GetUtcNow().UtcDateTime;
                        var skew = parameters.ClockSkew;
                        return expires.HasValue
                            && now <= expires.Value + skew
                            && (!notBefore.HasValue || now >= notBefore.Value - skew);
                    };
                });

                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);

                if (refGen is not null)
                {
                    services.RemoveAll<IReferenceCodeGenerator>();
                    services.AddSingleton(refGen);
                }

                if (preCommitInterceptor is not null)
                {
                    services.AddSingleton(preCommitInterceptor);
                    services.AddDbContext<AppDbContext>((_, options) =>
                        options.AddInterceptors(preCommitInterceptor));
                }

                configureExtraServices?.Invoke(services);
            });
    }

    public static Task<(HttpClient Client, SeededUser User, string AccessToken)> CreateAuthenticatedClientAsync(
        MawidFlowWebApplicationFactory factory,
        string role,
        ProviderLink link = ProviderLink.None) =>
        CatalogTestData.CreateAuthenticatedClientAsync(factory, role, link);

    public static async Task LinkProviderServicesAsync(
        IServiceProvider sp,
        Guid providerId,
        params Guid[] serviceIds)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var serviceId in serviceIds.Distinct())
        {
            db.ProviderServices.Add(new ProviderService
            {
                ProviderId = providerId,
                ServiceId = serviceId
            });
        }

        await db.SaveChangesAsync();
    }

    public static async Task<Customer> SeedCustomerAsync(
        IServiceProvider sp,
        string fullName = "Test Customer",
        string? phoneNormalized = null,
        string? email = null,
        string preferredLocale = "ar",
        int noShowCount = 0)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var now = time.GetUtcNow().UtcDateTime;
        var seq = Interlocked.Increment(ref _phoneCounter);

        var customer = new Customer
        {
            Id = Guid.CreateVersion7(),
            FullName = fullName,
            PhoneNormalized = phoneNormalized ?? $"+2010{seq:D8}",
            Email = email,
            PreferredLocale = preferredLocale,
            NoShowCount = noShowCount,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    public static async Task<Appointment> SeedAppointmentAsync(
        IServiceProvider sp,
        Guid providerId,
        Guid serviceId,
        Guid customerId,
        DateTime startUtc,
        int durationMinutes = 30,
        int bufferMinutes = 5,
        AppointmentStatus status = AppointmentStatus.Confirmed,
        PaymentStatus paymentStatus = PaymentStatus.Unpaid,
        decimal priceSnapshot = 300m,
        string? referenceCode = null,
        Guid? createdByUserId = null,
        string? internalNotes = null,
        string? cancellationReason = null,
        DateTime? cancelledAtUtc = null)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var now = time.GetUtcNow().UtcDateTime;
        var utcStart = DateTime.SpecifyKind(startUtc, DateTimeKind.Utc);
        var endUtc = utcStart.AddMinutes(durationMinutes);
        var bufferEndUtc = endUtc.AddMinutes(bufferMinutes);
        var seq = Interlocked.Increment(ref _refCounter);

        var appointment = new Appointment
        {
            Id = Guid.CreateVersion7(),
            ReferenceCode = referenceCode ?? $"MWF-2026-{seq:D4}",
            CustomerId = customerId,
            ProviderId = providerId,
            ServiceId = serviceId,
            StartUtc = utcStart,
            EndUtc = endUtc,
            BufferEndUtc = bufferEndUtc,
            Status = status,
            PaymentStatus = paymentStatus,
            PriceSnapshot = priceSnapshot,
            CreatedByUserId = createdByUserId,
            InternalNotes = internalNotes,
            CancellationReason = cancellationReason,
            CancelledAtUtc = cancelledAtUtc.HasValue
                ? DateTime.SpecifyKind(cancelledAtUtc.Value, DateTimeKind.Utc)
                : (status == AppointmentStatus.Cancelled ? now : null),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return appointment;
    }

    public static async Task<JsonDocument> AssertProblemDetailsAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal((int)expectedStatus, doc.RootElement.GetProperty("status").GetInt32());
        Assert.Equal(expectedCode, doc.RootElement.GetProperty("code").GetString());
        Assert.Equal($"urn:mawidflow:problem:{expectedCode}", doc.RootElement.GetProperty("type").GetString());
        return doc;
    }

    public static async Task<NotificationLog> WaitForEmailLogAsync(
        PostgresTestFixture fixture,
        Expression<Func<NotificationLog, bool>> predicate,
        TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (true)
        {
            await using var db = fixture.CreateDbContext();
            var match = await db.NotificationLogs
                .AsNoTracking()
                .Where(predicate)
                .OrderByDescending(n => n.CreatedAtUtc)
                .FirstOrDefaultAsync();

            if (match is not null)
            {
                return match;
            }

            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for expected NotificationLog row.");
            }

            await Task.Delay(50);
        }
    }
}
