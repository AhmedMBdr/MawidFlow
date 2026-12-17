using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MawidFlow.Application.Customers;
using MawidFlow.Application.Identity;
using MawidFlow.Domain.Enums;
using MawidFlow.IntegrationTests.CatalogAndSettings;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MawidFlow.IntegrationTests.ConcurrencyAndStaffOps;

[Trait("Category", "StaffOps")]
public sealed class CustomerEndpointsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    public Task InitializeAsync() => StaffOpsTestData.ResetDatabaseAsync(fixture);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task ListCustomers_SearchesByCaseInsensitiveNameAndPhoneSuffix_AndReturnsNoShowCount()
    {
        await using var factory = StaffOpsTestData.CreateFactory(fixture);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var layla = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Layla Al-Mansoor", "+201009998877", "layla@example.com", "ar", noShowCount: 2);
        await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Omar Khaled", "+201001112233", "omar@example.com", "en", noShowCount: 0);

        var byNameResp = await client.GetAsync("/api/admin/customers?search=lAyLa");
        Assert.Equal(HttpStatusCode.OK, byNameResp.StatusCode);
        var byName = await byNameResp.Content.ReadFromJsonAsync<CustomerListResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(byName);
        Assert.Equal(1, byName.Total);
        var item = Assert.Single(byName.Items);
        Assert.Equal(layla.Id, item.Id);
        Assert.Equal(2, item.NoShowCount);

        var byPhoneResp = await client.GetAsync("/api/admin/customers?search=8877");
        Assert.Equal(HttpStatusCode.OK, byPhoneResp.StatusCode);
        var byPhone = await byPhoneResp.Content.ReadFromJsonAsync<CustomerListResponse>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(byPhone);
        Assert.Equal([layla.Id], byPhone.Items.Select(c => c.Id).ToArray());

        var invalidResp = await client.GetAsync("/api/admin/customers?pageSize=101");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(invalidResp, HttpStatusCode.BadRequest, "validation-failed")) { }
    }

    [Fact]
    public async Task GetCustomerDetail_ReturnsNewestFirstAppointmentHistory_And404WhenUnknown()
    {
        await using var factory = StaffOpsTestData.CreateFactory(fixture);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);

        var service = await CatalogTestData.SeedServiceAsync(factory.Services, price: 420m);
        var provider = await CatalogTestData.SeedProviderAsync(factory.Services, serviceIds: [service.Id]);
        var customer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Nadia Hassan", "+201003334455", "nadia@example.com", "en", noShowCount: 1);

        var oldest = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc),
            status: AppointmentStatus.Completed, priceSnapshot: 400m);
        var newest = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            new DateTime(2026, 12, 25, 9, 0, 0, DateTimeKind.Utc),
            status: AppointmentStatus.Confirmed, priceSnapshot: 420m);
        var middle = await StaffOpsTestData.SeedAppointmentAsync(
            factory.Services, provider.Id, service.Id, customer.Id,
            new DateTime(2026, 12, 18, 9, 0, 0, DateTimeKind.Utc),
            status: AppointmentStatus.NoShow, priceSnapshot: 410m);

        var detailResp = await client.GetAsync($"/api/admin/customers/{customer.Id}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detail = await detailResp.Content.ReadFromJsonAsync<CustomerDetailDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(detail);
        Assert.Equal(customer.Id, detail.Id);
        Assert.Equal("+201003334455", detail.PhoneNormalized);
        Assert.Equal(1, detail.NoShowCount);
        Assert.Equal([newest.Id, middle.Id, oldest.Id], detail.Appointments.Select(a => a.Id).ToArray());
        Assert.Equal(420m, detail.Appointments[0].PriceSnapshot);

        var missingResp = await client.GetAsync($"/api/admin/customers/{Guid.NewGuid()}");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(missingResp, HttpStatusCode.NotFound, "not-found")) { }
    }

    [Fact]
    public async Task UpdateCustomer_UpdatesNameEmailLocale_AndKeepsPhoneNormalizedImmutable()
    {
        await using var factory = StaffOpsTestData.CreateFactory(fixture);
        var (client, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);

        var customer = await StaffOpsTestData.SeedCustomerAsync(
            factory.Services, "Old Name", "+201001234567", "old@example.com", "ar");

        var rawJson = JsonSerializer.Serialize(new
        {
            fullName = "  New Customer Name  ",
            email = "new@example.com",
            preferredLocale = "en",
            phoneNormalized = "+201099999999"
        }, StaffOpsTestData.JsonOptions);

        using var content = new StringContent(rawJson, Encoding.UTF8, "application/json");
        var updateResp = await client.PutAsync($"/api/admin/customers/{customer.Id}", content);
        Assert.Equal(HttpStatusCode.OK, updateResp.StatusCode);

        var updated = await updateResp.Content.ReadFromJsonAsync<CustomerDto>(StaffOpsTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal("New Customer Name", updated.FullName);
        Assert.Equal("new@example.com", updated.Email);
        Assert.Equal("en", updated.PreferredLocale);
        Assert.Equal("+201001234567", updated.PhoneNormalized);

        await using var db = fixture.CreateDbContext();
        var entity = await db.Customers.AsNoTracking().SingleAsync(c => c.Id == customer.Id);
        Assert.Equal("+201001234567", entity.PhoneNormalized);
        Assert.Equal("New Customer Name", entity.FullName);
        Assert.Equal("new@example.com", entity.Email);
        Assert.Equal("en", entity.PreferredLocale);
    }

    [Fact]
    public async Task CustomerEndpoints_AsProvider_Returns403Forbidden()
    {
        await using var factory = StaffOpsTestData.CreateFactory(fixture);
        var (providerClient, _, _) = await StaffOpsTestData.CreateAuthenticatedClientAsync(
            factory, StaffRoles.Provider, ProviderLink.Active);

        var customer = await StaffOpsTestData.SeedCustomerAsync(factory.Services, "Protected Patient");

        var listResp = await providerClient.GetAsync("/api/admin/customers");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(listResp, HttpStatusCode.Forbidden, "forbidden")) { }

        var detailResp = await providerClient.GetAsync($"/api/admin/customers/{customer.Id}");
        using (await StaffOpsTestData.AssertProblemDetailsAsync(detailResp, HttpStatusCode.Forbidden, "forbidden")) { }

        var updateResp = await providerClient.PutAsJsonAsync(
            $"/api/admin/customers/{customer.Id}",
            new UpdateCustomerRequest("Attempt Edit", null, "en"),
            StaffOpsTestData.JsonOptions);
        using (await StaffOpsTestData.AssertProblemDetailsAsync(updateResp, HttpStatusCode.Forbidden, "forbidden")) { }
    }
}
