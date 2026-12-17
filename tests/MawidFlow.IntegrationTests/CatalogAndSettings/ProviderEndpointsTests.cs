using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Catalog;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

[Trait("Category", "CatalogAndSettings")]
public sealed class ProviderEndpointsTests(PostgresTestFixture fixture)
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

    private static CreateProviderRequest CreateValidCreateRequest(
        string nameAr = "د. ليلى حسن",
        string nameEn = "Dr. Layla Hassan",
        string? specialtyAr = "  طب عام  ",
        string? specialtyEn = "   ",
        bool isActive = true,
        int displayOrder = 1,
        Guid? userId = null) =>
        new(
            NameAr: nameAr,
            NameEn: nameEn,
            SpecialtyAr: specialtyAr,
            SpecialtyEn: specialtyEn,
            IsActive: isActive,
            DisplayOrder: displayOrder,
            UserId: userId);

    private static UpdateProviderRequest CreateValidUpdateRequest(
        string nameAr = "د. ليلى حسن",
        string nameEn = "Dr. Layla Hassan",
        string? specialtyAr = "باطنة",
        string? specialtyEn = "Internal Medicine",
        bool isActive = true,
        int displayOrder = 1,
        Guid? userId = null) =>
        new(
            NameAr: nameAr,
            NameEn: nameEn,
            SpecialtyAr: specialtyAr,
            SpecialtyEn: specialtyEn,
            IsActive: isActive,
            DisplayOrder: displayOrder,
            UserId: userId);

    [Fact]
    public async Task GetPublicProvidersByService_FiltersActiveProviders_UpdatesOnUnlink_And404sUnknownOrInactiveService()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var activeService = await CatalogTestData.SeedServiceAsync(factory.Services, isActive: true);
        var inactiveService = await CatalogTestData.SeedServiceAsync(factory.Services, isActive: false);

        var providerOrder2 = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameAr: "د. ثاني",
            nameEn: "Dr. Second",
            isActive: true,
            displayOrder: 2,
            serviceIds: [activeService.Id]);

        var providerOrder1 = await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameAr: "د. أول",
            nameEn: "Dr. First",
            isActive: true,
            displayOrder: 1,
            serviceIds: [activeService.Id]);

        await CatalogTestData.SeedProviderAsync(
            factory.Services,
            nameAr: "د. متوقف",
            nameEn: "Dr. Inactive",
            isActive: false,
            displayOrder: 0,
            serviceIds: [activeService.Id]);

        using var publicClient = CatalogTestData.CreateClient(factory);

        // Active service returns only active linked providers in DisplayOrder, NameEn order
        var response = await publicClient.GetAsync($"/api/public/services/{activeService.Id}/providers");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rawJson = await response.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(rawJson))
        {
            Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                Assert.False(item.TryGetProperty("userId", out _));
                Assert.False(item.TryGetProperty("isActive", out _));
                Assert.False(item.TryGetProperty("displayOrder", out _));
                Assert.False(item.TryGetProperty("serviceIds", out _));
                Assert.False(item.TryGetProperty("createdAtUtc", out _));
            }
        }

        var providers = JsonSerializer.Deserialize<List<PublicProviderResponse>>(rawJson, CatalogTestData.JsonOptions);
        Assert.NotNull(providers);
        Assert.Equal(2, providers.Count);
        Assert.Equal(providerOrder1.Id, providers[0].Id);
        Assert.Equal(providerOrder2.Id, providers[1].Id);

        // Unlink providerOrder1 via PUT /api/admin/providers/{id}/services with []
        var unlinkResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{providerOrder1.Id}/services",
            new ReplaceProviderServicesRequest([]),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, unlinkResponse.StatusCode);
        var unlinked = await unlinkResponse.Content.ReadFromJsonAsync<AdminProviderResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(unlinked);
        Assert.Empty(unlinked.ServiceIds);

        var afterUnlinkResponse = await publicClient.GetAsync($"/api/public/services/{activeService.Id}/providers");
        Assert.Equal(HttpStatusCode.OK, afterUnlinkResponse.StatusCode);
        var afterUnlink = await afterUnlinkResponse.Content.ReadFromJsonAsync<List<PublicProviderResponse>>(CatalogTestData.JsonOptions);
        Assert.NotNull(afterUnlink);
        var remaining = Assert.Single(afterUnlink);
        Assert.Equal(providerOrder2.Id, remaining.Id);

        // Inactive service -> 404 not-found
        var inactiveResp = await publicClient.GetAsync($"/api/public/services/{inactiveService.Id}/providers");
        Assert.Equal(HttpStatusCode.NotFound, inactiveResp.StatusCode);
        await AssertProblemCodeAsync(inactiveResp, "not-found");

        // Unknown service -> 404 not-found
        var unknownResp = await publicClient.GetAsync($"/api/public/services/{Guid.NewGuid()}/providers");
        Assert.Equal(HttpStatusCode.NotFound, unknownResp.StatusCode);
        await AssertProblemCodeAsync(unknownResp, "not-found");
    }

    [Fact]
    public async Task ProviderUserLinking_EnforcesProviderRole_UniqueLink_AndReassignAfterUnlink()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var receptionist = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Receptionist);
        var providerUser = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Provider);

        // Unknown userId -> 404 not-found
        var unknownUserResp = await adminClient.PostAsJsonAsync(
            "/api/admin/providers",
            CreateValidCreateRequest(userId: Guid.NewGuid()),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, unknownUserResp.StatusCode);
        await AssertProblemCodeAsync(unknownUserResp, "not-found");

        // Receptionist user -> 422 provider-role-required
        var wrongRoleResp = await adminClient.PostAsJsonAsync(
            "/api/admin/providers",
            CreateValidCreateRequest(userId: receptionist.Id),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, wrongRoleResp.StatusCode);
        await AssertProblemCodeAsync(wrongRoleResp, "provider-role-required");

        // Provider-role user -> 201 with userId populated
        var createFirstResp = await adminClient.PostAsJsonAsync(
            "/api/admin/providers",
            CreateValidCreateRequest(nameAr: "د. أولى", nameEn: "Dr. First", userId: providerUser.Id),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createFirstResp.StatusCode);
        var firstProvider = await createFirstResp.Content.ReadFromJsonAsync<AdminProviderResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(firstProvider);
        Assert.Equal($"/api/admin/providers/{firstProvider.Id}", createFirstResp.Headers.Location?.OriginalString);
        Assert.Equal(providerUser.Id, firstProvider.UserId);
        Assert.Equal("طب عام", firstProvider.SpecialtyAr);
        Assert.Null(firstProvider.SpecialtyEn);

        // Linking same Provider-role user to a second provider -> 409 duplicate-resource
        var duplicateResp = await adminClient.PostAsJsonAsync(
            "/api/admin/providers",
            CreateValidCreateRequest(nameAr: "د. ثانية", nameEn: "Dr. Second", userId: providerUser.Id),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResp.StatusCode);
        await AssertProblemCodeAsync(duplicateResp, "duplicate-resource");

        // Create second provider unlinked, then unlink first and link second
        var createSecondResp = await adminClient.PostAsJsonAsync(
            "/api/admin/providers",
            CreateValidCreateRequest(nameAr: "د. ثانية", nameEn: "Dr. Second", userId: null),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Created, createSecondResp.StatusCode);
        var secondProvider = await createSecondResp.Content.ReadFromJsonAsync<AdminProviderResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(secondProvider);
        Assert.Null(secondProvider.UserId);

        // Unlink first provider (userId: null) -> 200
        var unlinkResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{firstProvider.Id}",
            CreateValidUpdateRequest(nameAr: "د. أولى", nameEn: "Dr. First", userId: null),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, unlinkResp.StatusCode);
        var unlinkedFirst = await unlinkResp.Content.ReadFromJsonAsync<AdminProviderResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(unlinkedFirst);
        Assert.Null(unlinkedFirst.UserId);

        // Now link the same user to the second provider -> 200
        var relinkResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{secondProvider.Id}",
            CreateValidUpdateRequest(nameAr: "د. ثانية", nameEn: "Dr. Second", userId: providerUser.Id),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, relinkResp.StatusCode);
        var relinkedSecond = await relinkResp.Content.ReadFromJsonAsync<AdminProviderResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(relinkedSecond);
        Assert.Equal(providerUser.Id, relinkedSecond.UserId);
    }

    [Fact]
    public async Task DeactivateProvider_BlockedByFutureActiveAppointment_SucceedsOnceCancelled()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);
        var customer = await CatalogTestData.SeedCustomerAsync(factory.Services);

        var futureStart = DateTime.UtcNow.AddDays(2);
        var futureAppt = await CatalogTestData.SeedAppointmentAsync(
            factory.Services,
            provider.Id,
            service.Id,
            customer.Id,
            futureStart,
            status: AppointmentStatus.Confirmed,
            referenceCode: "MWF-2026-7777");

        // Attempt deactivation while future Confirmed appointment exists -> 409 provider-has-future-appointments
        var blockedResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{provider.Id}",
            CreateValidUpdateRequest(isActive: false),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, blockedResp.StatusCode);

        var raw = await blockedResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(raw))
        {
            Assert.Equal("provider-has-future-appointments", doc.RootElement.GetProperty("code").GetString());
            var conflicts = doc.RootElement.GetProperty("conflicts");
            Assert.Equal(JsonValueKind.Array, conflicts.ValueKind);
            var conflict = Assert.Single(conflicts.EnumerateArray());
            Assert.Equal(futureAppt.Id, conflict.GetProperty("appointmentId").GetGuid());
            Assert.Equal("MWF-2026-7777", conflict.GetProperty("referenceCode").GetString());
        }

        // Mark appointment Cancelled in DB -> deactivation now succeeds
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Appointments
                .Where(a => a.Id == futureAppt.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(a => a.Status, AppointmentStatus.Cancelled)
                    .SetProperty(a => a.CancelledAtUtc, DateTime.UtcNow));
        }

        var deactivateResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{provider.Id}",
            CreateValidUpdateRequest(isActive: false),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, deactivateResp.StatusCode);

        var updated = await deactivateResp.Content.ReadFromJsonAsync<AdminProviderResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.False(updated.IsActive);
        Assert.Single(updated.ServiceIds, service.Id);
    }

    [Fact]
    public async Task ReplaceProviderServices_WithUnknownServiceId_Returns404AndLeavesExistingLinksUntouched()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var existingService = await CatalogTestData.SeedServiceAsync(factory.Services);
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [existingService.Id]);

        var badResp = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{provider.Id}/services",
            new ReplaceProviderServicesRequest([existingService.Id, Guid.NewGuid()]),
            CatalogTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.NotFound, badResp.StatusCode);
        await AssertProblemCodeAsync(badResp, "not-found");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var persistedLinks = await db.ProviderServices
            .AsNoTracking()
            .Where(ps => ps.ProviderId == provider.Id)
            .Select(ps => ps.ServiceId)
            .ToListAsync();

        var singleLink = Assert.Single(persistedLinks);
        Assert.Equal(existingService.Id, singleLink);
    }

    [Fact]
    public async Task AdminProvidersEndpoints_EnforceFr023RbacPolicies_AndHaveNoDeleteRoute()
    {
        await using var factory = CreateFactory();
        var service = await CatalogTestData.SeedServiceAsync(factory.Services);
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);

        // Unauthenticated -> 401
        using var anonClient = CatalogTestData.CreateClient(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/admin/providers")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonClient.PostAsJsonAsync("/api/admin/providers", CreateValidCreateRequest(), CatalogTestData.JsonOptions)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}", CreateValidUpdateRequest(), CatalogTestData.JsonOptions)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}/services", new ReplaceProviderServicesRequest([]), CatalogTestData.JsonOptions)).StatusCode);

        // Receptionist -> GET 200 (StaffDesk), POST/PUT/PUT services 403 (AdminOnly)
        var (receptionistClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        using (receptionistClient)
        {
            var getResp = await receptionistClient.GetAsync("/api/admin/providers");
            Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);
            var list = await getResp.Content.ReadFromJsonAsync<List<AdminProviderResponse>>(CatalogTestData.JsonOptions);
            Assert.NotNull(list);
            var listed = Assert.Single(list, p => p.Id == provider.Id);
            Assert.Contains(service.Id, listed.ServiceIds);

            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await receptionistClient.PostAsJsonAsync("/api/admin/providers", CreateValidCreateRequest(), CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await receptionistClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}", CreateValidUpdateRequest(), CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await receptionistClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}/services", new ReplaceProviderServicesRequest([]), CatalogTestData.JsonOptions)).StatusCode);
        }

        // Provider -> 403 on all admin provider routes
        var (providerClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(
            factory,
            StaffRoles.Provider,
            link: ProviderLink.Active);
        using (providerClient)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.GetAsync("/api/admin/providers")).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await providerClient.PostAsJsonAsync("/api/admin/providers", CreateValidCreateRequest(), CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await providerClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}", CreateValidUpdateRequest(), CatalogTestData.JsonOptions)).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await providerClient.PutAsJsonAsync($"/api/admin/providers/{provider.Id}/services", new ReplaceProviderServicesRequest([]), CatalogTestData.JsonOptions)).StatusCode);
        }

        // Admin -> DELETE route does not exist (405 Method Not Allowed)
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using (adminClient)
        {
            var deleteResp = await adminClient.DeleteAsync($"/api/admin/providers/{provider.Id}");
            Assert.Equal(HttpStatusCode.MethodNotAllowed, deleteResp.StatusCode);
        }
    }

    private static async Task AssertProblemCodeAsync(HttpResponseMessage response, string expectedCode)
    {
        var raw = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(raw);
        Assert.True(doc.RootElement.TryGetProperty("code", out var codeProp), $"Missing 'code' in: {raw}");
        Assert.Equal(expectedCode, codeProp.GetString());
    }
}
