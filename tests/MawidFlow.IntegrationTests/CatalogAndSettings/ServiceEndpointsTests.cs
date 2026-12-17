using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Catalog;
using MawidFlow.Application.Identity;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

[Trait("Category", "CatalogAndSettings")]
public sealed class ServiceEndpointsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateDbContext();
        await db.Appointments.ExecuteDeleteAsync();
        await db.ProviderServices.ExecuteDeleteAsync();
        await db.Providers.ExecuteDeleteAsync();
        await db.Services.ExecuteDeleteAsync();
        await db.Customers.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private MawidFlowWebApplicationFactory CreateFactory() => new(fixture.ConnectionString);

    private static CreateServiceRequest CreateValidCreateRequest(
        string nameAr = "استشارة طبية",
        string nameEn = "Medical Consultation",
        string? descriptionAr = "  وصف الخدمة  ",
        string? descriptionEn = "   ",
        int durationMinutes = 30,
        int bufferMinutes = 10,
        decimal price = 500.00m,
        bool isActive = true,
        int displayOrder = 1) =>
        new(
            NameAr: nameAr,
            NameEn: nameEn,
            DescriptionAr: descriptionAr,
            DescriptionEn: descriptionEn,
            DurationMinutes: durationMinutes,
            BufferMinutes: bufferMinutes,
            Price: price,
            IsActive: isActive,
            DisplayOrder: displayOrder);

    private static UpdateServiceRequest CreateValidUpdateRequest(
        string nameAr = "استشارة محدثة",
        string nameEn = "Updated Consultation",
        string? descriptionAr = "وصف محدث",
        string? descriptionEn = "Updated description",
        int durationMinutes = 60,
        int bufferMinutes = 20,
        decimal price = 750.00m,
        bool isActive = true,
        int displayOrder = 2) =>
        new(
            NameAr: nameAr,
            NameEn: nameEn,
            DescriptionAr: descriptionAr,
            DescriptionEn: descriptionEn,
            DurationMinutes: durationMinutes,
            BufferMinutes: bufferMinutes,
            Price: price,
            IsActive: isActive,
            DisplayOrder: displayOrder);

    [Fact]
    public async Task GetPublicServices_FiltersToActiveServicesWithActiveProvider_OrderedByDisplayOrderThenNameEn()
    {
        await using var factory = CreateFactory();

        // (a) inactive service with active provider
        var inactiveService = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            nameAr: "خدمة متوقفة",
            nameEn: "Inactive Service",
            isActive: false,
            displayOrder: 0);

        // (b) active service with no provider
        await CatalogTestData.SeedServiceAsync(
            factory.Services,
            nameAr: "خدمة بدون مقدم",
            nameEn: "Unassigned Active Service",
            isActive: true,
            displayOrder: 0);

        // (c) active service with only an inactive provider
        var activeServiceInactiveProvider = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            nameAr: "خدمة لمقدم متوقف",
            nameEn: "Inactive Provider Service",
            isActive: true,
            displayOrder: 0);

        // (d) two active services linked to an active provider with DisplayOrder 2 and 1
        var serviceOrder2 = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            nameAr: "خدمة ثانية",
            nameEn: "Second Service",
            durationMinutes: 45,
            price: 400m,
            isActive: true,
            displayOrder: 2);

        var serviceOrder1 = await CatalogTestData.SeedServiceAsync(
            factory.Services,
            nameAr: "خدمة أولى",
            nameEn: "First Service",
            durationMinutes: 30,
            price: 250m,
            isActive: true,
            displayOrder: 1);

        await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameAr: "د. نشط",
            nameEn: "Dr. Active",
            isActive: true,
            serviceIds: [inactiveService.Id, serviceOrder2.Id, serviceOrder1.Id]);

        await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameAr: "د. متوقف",
            nameEn: "Dr. Inactive",
            isActive: false,
            serviceIds: [activeServiceInactiveProvider.Id]);

        using var client = CatalogTestData.CreateClient(factory);
        var response = await client.GetAsync("/api/public/services");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rawJson = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(rawJson);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            Assert.False(item.TryGetProperty("bufferMinutes", out _));
            Assert.False(item.TryGetProperty("isActive", out _));
            Assert.False(item.TryGetProperty("displayOrder", out _));
            Assert.False(item.TryGetProperty("createdAtUtc", out _));
        }

        var services = JsonSerializer.Deserialize<List<PublicServiceResponse>>(rawJson, CatalogTestData.JsonOptions);
        Assert.NotNull(services);
        Assert.Equal(2, services.Count);
        Assert.Equal(serviceOrder1.Id, services[0].Id);
        Assert.Equal("First Service", services[0].NameEn);
        Assert.Equal(serviceOrder2.Id, services[1].Id);
        Assert.Equal("Second Service", services[1].NameEn);
    }

    [Fact]
    public async Task CreateAndUpdateService_PersistsChanges_AndPreservesExistingAppointmentSnapshots()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var _ = adminClient;

        var createResponse = await adminClient.PostAsJsonAsync(
            "/api/admin/services",
            CreateValidCreateRequest(durationMinutes: 30, bufferMinutes: 10, price: 500.00m),
            CatalogTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        Assert.NotNull(createResponse.Headers.Location);

        var created = await createResponse.Content.ReadFromJsonAsync<AdminServiceResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(created);
        Assert.Equal($"/api/admin/services/{created.Id}", createResponse.Headers.Location!.OriginalString);
        Assert.Equal("وصف الخدمة", created.DescriptionAr);
        Assert.Null(created.DescriptionEn);
        Assert.Equal(500.00m, created.Price);
        Assert.Equal(30, created.DurationMinutes);
        Assert.Equal(10, created.BufferMinutes);

        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [created.Id]);
        var customer = await CatalogTestData.SeedCustomerAsync(factory.Services);
        var startUtc = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc);
        var seededAppointment = await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            provider.Id,
            created.Id,
            customer.Id,
            startUtc,
            durationMinutes: 30,
            bufferMinutes: 10,
            priceSnapshot: 500.00m);

        var updateResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/services/{created.Id}",
            CreateValidUpdateRequest(durationMinutes: 60, bufferMinutes: 20, price: 750.00m),
            CatalogTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        var updated = await updateResponse.Content.ReadFromJsonAsync<AdminServiceResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal(created.Id, updated.Id);
        Assert.Equal(750.00m, updated.Price);
        Assert.Equal(60, updated.DurationMinutes);
        Assert.Equal(20, updated.BufferMinutes);
        Assert.Equal("Updated Consultation", updated.NameEn);
        Assert.Equal(created.CreatedAtUtc, updated.CreatedAtUtc);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reloadedAppointment = await db.Appointments.AsNoTracking().SingleAsync(a => a.Id == seededAppointment.Id);

        Assert.Equal(500.00m, reloadedAppointment.PriceSnapshot);
        Assert.Equal(startUtc.AddMinutes(30), DateTime.SpecifyKind(reloadedAppointment.EndUtc, DateTimeKind.Utc));
        Assert.Equal(startUtc.AddMinutes(40), DateTime.SpecifyKind(reloadedAppointment.BufferEndUtc, DateTimeKind.Utc));
    }

    [Fact]
    public async Task CreateService_InvalidDuration_Returns400ValidationFailedWithDurationMinutesError()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var _ = adminClient;

        var response = await adminClient.PostAsJsonAsync(
            "/api/admin/services",
            CreateValidCreateRequest(durationMinutes: 4),
            CatalogTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertValidationErrorAsync(response, "durationMinutes", "RANGE_5_480");
    }

    [Fact]
    public async Task UpdateService_UnknownId_Returns404NotFound()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var _ = adminClient;

        var response = await adminClient.PutAsJsonAsync(
            $"/api/admin/services/{Guid.NewGuid()}",
            CreateValidUpdateRequest(),
            CatalogTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertProblemCodeAsync(response, "not-found");
    }

    [Fact]
    public async Task AdminServicesEndpoints_EnforceFr023RbacPolicies()
    {
        await using var factory = CreateFactory();
        var seededService = await CatalogTestData.SeedServiceAsync(factory.Services, isActive: false);

        // Unauthenticated -> 401
        using var anonClient = CatalogTestData.CreateClient(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/admin/services")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonClient.PostAsJsonAsync("/api/admin/services", CreateValidCreateRequest(), CatalogTestData.JsonOptions)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonClient.PutAsJsonAsync($"/api/admin/services/{seededService.Id}", CreateValidUpdateRequest(), CatalogTestData.JsonOptions)).StatusCode);

        // Receptionist -> GET 200 (StaffDesk), POST/PUT 403 (AdminOnly)
        var (receptionistClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        using (receptionistClient)
        {
            var getResponse = await receptionistClient.GetAsync("/api/admin/services");
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var list = await getResponse.Content.ReadFromJsonAsync<List<AdminServiceResponse>>(CatalogTestData.JsonOptions);
            Assert.NotNull(list);
            Assert.Contains(list, s => s.Id == seededService.Id && !s.IsActive);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await receptionistClient.PostAsJsonAsync("/api/admin/services", CreateValidCreateRequest(), CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await receptionistClient.PutAsJsonAsync($"/api/admin/services/{seededService.Id}", CreateValidUpdateRequest(), CatalogTestData.JsonOptions)).StatusCode);
        }

        // Provider -> GET/POST/PUT 403
        var (providerClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(
            factory,
            StaffRoles.Provider,
            link: ProviderLink.Active);
        using (providerClient)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.GetAsync("/api/admin/services")).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await providerClient.PostAsJsonAsync("/api/admin/services", CreateValidCreateRequest(), CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await providerClient.PutAsJsonAsync($"/api/admin/services/{seededService.Id}", CreateValidUpdateRequest(), CatalogTestData.JsonOptions)).StatusCode);
        }
    }

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        Assert.True(doc.RootElement.TryGetProperty("code", out var codeProp), $"Missing 'code' in: {raw}");
        Assert.Equal(expectedCode, codeProp.GetString());
    }

    private static async Task AssertValidationErrorAsync(
        HttpResponseMessage response,
        string expectedField,
        string expectedMessageKey)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        Assert.Equal("validation-failed", doc.RootElement.GetProperty("code").GetString());
        var fieldErrors = doc.RootElement.GetProperty("errors").GetProperty(expectedField);
        var messages = fieldErrors.EnumerateArray().Select(e => e.GetString()).ToArray();
        Assert.Contains(expectedMessageKey, messages);
    }
}
