using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

public static class CatalogTestData
{
    private static int _phoneCounter = 1000000;
    private static int _refCounter = 1000;

    public static JsonSerializerOptions JsonOptions { get; } = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public static HttpClient CreateClient(MawidFlowWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });

    public static async Task<(SeededUser User, string AccessToken)> CreateStaffAndLoginAsync(
        MawidFlowWebApplicationFactory factory,
        HttpClient client,
        string role,
        bool isActive = true,
        ProviderLink link = ProviderLink.None)
    {
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, role, isActive, link);
        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(seeded.Email, seeded.Password),
            JsonOptions);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        Assert.NotNull(auth);
        return (seeded, auth.AccessToken);
    }

    public static async Task<(HttpClient Client, SeededUser User, string AccessToken)> CreateAuthenticatedClientAsync(
        MawidFlowWebApplicationFactory factory,
        string role,
        ProviderLink link = ProviderLink.None)
    {
        var client = CreateClient(factory);
        var (user, token) = await CreateStaffAndLoginAsync(factory, client, role, isActive: true, link: link);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (client, user, token);
    }

    public static async Task<Service> SeedServiceAsync(
        IServiceProvider sp,
        string nameAr = "كشف عام",
        string nameEn = "General Consultation",
        int durationMinutes = 30,
        int bufferMinutes = 5,
        decimal price = 300m,
        bool isActive = true,
        int displayOrder = 0)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var service = new Service
        {
            Id = Guid.CreateVersion7(),
            NameAr = nameAr,
            NameEn = nameEn,
            DurationMinutes = durationMinutes,
            BufferMinutes = bufferMinutes,
            Price = price,
            IsActive = isActive,
            DisplayOrder = displayOrder,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime
        };

        db.Services.Add(service);
        await db.SaveChangesAsync();
        return service;
    }

    public static async Task<Provider> SeedProviderAsync(
        IServiceProvider sp,
        string nameAr = "د. أحمد علي",
        string nameEn = "Dr. Ahmed Ali",
        Guid? userId = null,
        bool isActive = true,
        int displayOrder = 0,
        IEnumerable<Guid>? serviceIds = null)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var time = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var provider = new Provider
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            NameAr = nameAr,
            NameEn = nameEn,
            IsActive = isActive,
            DisplayOrder = displayOrder,
            CreatedAtUtc = time.GetUtcNow().UtcDateTime
        };

        db.Providers.Add(provider);

        if (serviceIds is not null)
        {
            foreach (var serviceId in serviceIds.Distinct())
            {
                db.ProviderServices.Add(new ProviderService
                {
                    ProviderId = provider.Id,
                    ServiceId = serviceId
                });
            }
        }

        await db.SaveChangesAsync();
        return provider;
    }

    public static async Task<Customer> SeedCustomerAsync(
        IServiceProvider sp,
        string fullName = "Test Customer",
        string? phoneNormalized = null)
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
            PreferredLocale = "ar",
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
        decimal priceSnapshot = 300m,
        string? referenceCode = null)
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
            PaymentStatus = PaymentStatus.Unpaid,
            PriceSnapshot = priceSnapshot,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return appointment;
    }
}
