using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Catalog;
using MawidFlow.Application.Identity;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

[Trait("Category", "CatalogAndSettings")]
public sealed class StaffUserEndpointsTests(PostgresTestFixture fixture)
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
        await db.RefreshTokens.ExecuteDeleteAsync();
        await db.UserRoles.ExecuteDeleteAsync();
        await db.Users.ExecuteDeleteAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private MawidFlowWebApplicationFactory CreateFactory() => new(fixture.ConnectionString);

    [Fact]
    public async Task ListUsers_ReturnsSeededUsersWithRoleAndLinkedProviderId()
    {
        await using var factory = CreateFactory();
        var (adminClient, admin, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var receptionist = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Receptionist);
        var providerUser = await IdentityTestData.CreateUserAsync(
            factory.Services,
            StaffRoles.Provider,
            isActive: true,
            link: ProviderLink.Active);

        var response = await adminClient.GetAsync("/api/admin/users");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var users = await response.Content.ReadFromJsonAsync<List<StaffUserResponse>>(CatalogTestData.JsonOptions);
        Assert.NotNull(users);
        Assert.Equal(3, users.Count);

        var adminRow = Assert.Single(users, u => u.Id == admin.Id);
        Assert.Equal(admin.Email, adminRow.Email);
        Assert.Equal(StaffRoles.Admin, adminRow.Role);
        Assert.True(adminRow.IsActive);
        Assert.Null(adminRow.ProviderId);

        var receptionistRow = Assert.Single(users, u => u.Id == receptionist.Id);
        Assert.Equal(StaffRoles.Receptionist, receptionistRow.Role);
        Assert.Null(receptionistRow.ProviderId);

        var providerRow = Assert.Single(users, u => u.Id == providerUser.Id);
        Assert.Equal(StaffRoles.Provider, providerRow.Role);
        Assert.Equal(providerUser.ProviderId, providerRow.ProviderId);
    }

    [Fact]
    public async Task CreateUser_CreatesReceptionistWhoCanLogin_AndRejectsDuplicateEmailAndWeakPassword()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var email = $"reception-{Guid.NewGuid():N}@clinic.test";
        var createRequest = new CreateStaffUserRequest(
            Email: $"  {email}  ",
            FullName: "  Nadia Karim  ",
            Role: StaffRoles.Receptionist,
            Password: "Str0ng!Password");

        var createResponse = await adminClient.PostAsJsonAsync(
            "/api/admin/users",
            createRequest,
            CatalogTestData.JsonOptions);

        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.Content.ReadFromJsonAsync<StaffUserResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(created);
        Assert.Equal($"/api/admin/users/{created.Id}", createResponse.Headers.Location?.ToString());
        Assert.Equal(email, created.Email);
        Assert.Equal("Nadia Karim", created.FullName);
        Assert.Equal(StaffRoles.Receptionist, created.Role);
        Assert.True(created.IsActive);
        Assert.Null(created.ProviderId);

        // Newly created Receptionist can immediately log in
        using var loginClient = CatalogTestData.CreateClient(factory);
        var loginResponse = await loginClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(email, "Str0ng!Password"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        // Duplicate email -> 409 duplicate-resource
        var duplicateResponse = await adminClient.PostAsJsonAsync(
            "/api/admin/users",
            createRequest with { Email = email.ToUpperInvariant() },
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, duplicateResponse.StatusCode);
        await AssertProblemTypeAsync(duplicateResponse, "urn:mawidflow:problem:duplicate-resource");

        // Weak password (passes length 8-128, fails ASP.NET Core Identity complexity) -> 400 validation-failed
        var weakPasswordResponse = await adminClient.PostAsJsonAsync(
            "/api/admin/users",
            new CreateStaffUserRequest(
                Email: $"weak-{Guid.NewGuid():N}@clinic.test",
                FullName: "Weak Password User",
                Role: StaffRoles.Receptionist,
                Password: "alllowercasepassword"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, weakPasswordResponse.StatusCode);
        using var weakDoc = await ParseProblemAsync(weakPasswordResponse, "urn:mawidflow:problem:validation-failed");
        Assert.True(weakDoc.RootElement.TryGetProperty("errors", out var errorsProp));
        Assert.True(errorsProp.TryGetProperty("password", out _));
    }

    [Fact]
    public async Task UpdateUser_LastAdminGuard_IgnoresInactiveAdmins_AndRevokesRefreshTokenOnDeactivation()
    {
        await using var factory = CreateFactory();

        // Seed 1 active Admin + 1 inactive Admin (Review Focus #5)
        var (adminClient, activeAdmin, adminRefreshCookie) = await CreateAuthenticatedClientWithRefreshCookieAsync(
            factory,
            StaffRoles.Admin);
        using var adminClientScope = adminClient;

        await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin, isActive: false);

        // Trying to demote the sole active Admin -> 409 last-admin
        var demoteResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/users/{activeAdmin.Id}",
            new UpdateStaffUserRequest("Sole Admin", StaffRoles.Receptionist, IsActive: true),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, demoteResponse.StatusCode);
        await AssertProblemTypeAsync(demoteResponse, "urn:mawidflow:problem:last-admin");

        // Trying to deactivate the sole active Admin -> 409 last-admin
        var deactivateResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/users/{activeAdmin.Id}",
            new UpdateStaffUserRequest("Sole Admin", StaffRoles.Admin, IsActive: false),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, deactivateResponse.StatusCode);
        await AssertProblemTypeAsync(deactivateResponse, "urn:mawidflow:problem:last-admin");

        // Seed a second active Admin -> deactivating the first Admin now succeeds (200)
        var (secondAdminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var secondAdminClientScope = secondAdminClient;

        var deactivateAfterSecondResponse = await secondAdminClient.PutAsJsonAsync(
            $"/api/admin/users/{activeAdmin.Id}",
            new UpdateStaffUserRequest("Deactivated Admin", StaffRoles.Admin, IsActive: false),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, deactivateAfterSecondResponse.StatusCode);

        var updated = await deactivateAfterSecondResponse.Content.ReadFromJsonAsync<StaffUserResponse>(
            CatalogTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.False(updated.IsActive);
        Assert.Equal("Deactivated Admin", updated.FullName);

        // Deactivated Admin's prior refresh token is revoked -> 401
        using var refreshClient = CatalogTestData.CreateClient(factory);
        using var refreshRequest = CreateRefreshRequest(adminRefreshCookie);
        var refreshResponse = await refreshClient.SendAsync(refreshRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshResponse.StatusCode);
    }

    [Fact]
    public async Task UpdateUser_ProviderUserLinkedGuard_BlocksRoleChangeUntilUnlinked()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var providerUser = await IdentityTestData.CreateUserAsync(
            factory.Services,
            StaffRoles.Provider,
            isActive: true,
            link: ProviderLink.Active);
        Assert.NotNull(providerUser.ProviderId);

        // Changing role of linked Provider user -> 409 provider-user-linked
        var blockedResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/users/{providerUser.Id}",
            new UpdateStaffUserRequest("Dr. Test", StaffRoles.Receptionist, IsActive: true),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, blockedResponse.StatusCode);
        await AssertProblemTypeAsync(blockedResponse, "urn:mawidflow:problem:provider-user-linked");

        // Unlink provider via PUT /api/admin/providers/{providerId} (userId: null)
        var unlinkResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/providers/{providerUser.ProviderId}",
            new UpdateProviderRequest(
                NameAr: "د. اختبار",
                NameEn: "Dr. Test",
                SpecialtyAr: null,
                SpecialtyEn: null,
                IsActive: true,
                DisplayOrder: 0,
                UserId: null),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, unlinkResponse.StatusCode);

        // Changing role now succeeds (200)
        var allowedResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/users/{providerUser.Id}",
            new UpdateStaffUserRequest("Former Provider", StaffRoles.Receptionist, IsActive: true),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, allowedResponse.StatusCode);

        var updated = await allowedResponse.Content.ReadFromJsonAsync<StaffUserResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal(StaffRoles.Receptionist, updated.Role);
        Assert.Null(updated.ProviderId);
    }

    [Fact]
    public async Task ResetPassword_UpdatesPassword_RevokesRefreshToken_AndRollsBackOnWeakPassword()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var (staffClient, staffUser, staffRefreshCookie) = await CreateAuthenticatedClientWithRefreshCookieAsync(
            factory,
            StaffRoles.Receptionist);
        using var staffClientScope = staffClient;

        // Weak password fails with 400 validation-failed and preserves existing password
        var weakResetResponse = await adminClient.PostAsJsonAsync(
            $"/api/admin/users/{staffUser.Id}/reset-password",
            new ResetStaffPasswordRequest("alllowercasepassword"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, weakResetResponse.StatusCode);
        using var weakDoc = await ParseProblemAsync(weakResetResponse, "urn:mawidflow:problem:validation-failed");
        Assert.True(weakDoc.RootElement.GetProperty("errors").TryGetProperty("password", out _));

        using var authClient = CatalogTestData.CreateClient(factory);
        var stillValidLogin = await authClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(staffUser.Email, staffUser.Password),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, stillValidLogin.StatusCode);

        // Valid strong password succeeds (200)
        const string newPassword = "New!StrongPassword2026";
        var resetResponse = await adminClient.PostAsJsonAsync(
            $"/api/admin/users/{staffUser.Id}/reset-password",
            new ResetStaffPasswordRequest(newPassword),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, resetResponse.StatusCode);

        // Old password fails login (401)
        var oldPasswordLogin = await authClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(staffUser.Email, staffUser.Password),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPasswordLogin.StatusCode);

        // New password succeeds login (200)
        var newPasswordLogin = await authClient.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(staffUser.Email, newPassword),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, newPasswordLogin.StatusCode);

        // Prior refresh cookie is revoked (401)
        using var refreshRequest = CreateRefreshRequest(staffRefreshCookie);
        var refreshResponse = await authClient.SendAsync(refreshRequest);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshResponse.StatusCode);
    }

    [Theory]
    [InlineData(StaffRoles.Receptionist)]
    [InlineData(StaffRoles.Provider)]
    public async Task Rbac_NonAdminRolesReceive403OnAllFourUserEndpoints(string role)
    {
        await using var factory = CreateFactory();
        var link = string.Equals(role, StaffRoles.Provider, StringComparison.Ordinal)
            ? ProviderLink.Active
            : ProviderLink.None;
        var (client, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, role, link);
        using var clientScope = client;

        var targetId = Guid.CreateVersion7();

        var listResponse = await client.GetAsync("/api/admin/users");
        Assert.Equal(HttpStatusCode.Forbidden, listResponse.StatusCode);

        var createResponse = await client.PostAsJsonAsync(
            "/api/admin/users",
            new CreateStaffUserRequest("forbidden@clinic.test", "Test User", StaffRoles.Receptionist, "Passw0rd!"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, createResponse.StatusCode);

        var updateResponse = await client.PutAsJsonAsync(
            $"/api/admin/users/{targetId}",
            new UpdateStaffUserRequest("Test User", StaffRoles.Receptionist, true),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, updateResponse.StatusCode);

        var resetResponse = await client.PostAsJsonAsync(
            $"/api/admin/users/{targetId}/reset-password",
            new ResetStaffPasswordRequest("NewPassw0rd!"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Forbidden, resetResponse.StatusCode);
    }

    [Fact]
    public async Task UnknownUserId_Returns404_AndDeleteRouteDoesNotExist()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var adminClientScope = adminClient;

        var unknownId = Guid.CreateVersion7();

        var updateResponse = await adminClient.PutAsJsonAsync(
            $"/api/admin/users/{unknownId}",
            new UpdateStaffUserRequest("Missing User", StaffRoles.Receptionist, true),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, updateResponse.StatusCode);
        await AssertProblemTypeAsync(updateResponse, "urn:mawidflow:problem:not-found");

        var resetResponse = await adminClient.PostAsJsonAsync(
            $"/api/admin/users/{unknownId}/reset-password",
            new ResetStaffPasswordRequest("NewPassw0rd!"),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.NotFound, resetResponse.StatusCode);
        await AssertProblemTypeAsync(resetResponse, "urn:mawidflow:problem:not-found");

        // No DELETE endpoint exposed (FR-052)
        var deleteResponse = await adminClient.DeleteAsync($"/api/admin/users/{unknownId}");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, deleteResponse.StatusCode);
    }

    private static async Task<(HttpClient Client, SeededUser User, string RefreshCookie)> CreateAuthenticatedClientWithRefreshCookieAsync(
        MawidFlowWebApplicationFactory factory,
        string role)
    {
        var user = await IdentityTestData.CreateUserAsync(factory.Services, role, isActive: true);
        var client = CatalogTestData.CreateClient(factory);
        var loginResponse = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(user.Email, user.Password),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        var auth = await loginResponse.Content.ReadFromJsonAsync<AuthResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(auth);

        var setCookie = Assert.Single(
            loginResponse.Headers.GetValues("Set-Cookie"),
            c => c.StartsWith("mwf_rt=", StringComparison.Ordinal));
        var cookiePair = setCookie.Split(';', 2)[0];

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return (client, user, cookiePair);
    }

    private static HttpRequestMessage CreateRefreshRequest(string refreshCookiePair)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        request.Headers.Add("X-Requested-With", "mawidflow");
        request.Headers.Add("Cookie", refreshCookiePair);
        return request;
    }

    private static async Task AssertProblemTypeAsync(HttpResponseMessage response, string expectedType)
    {
        using var doc = await ParseProblemAsync(response, expectedType);
        Assert.NotNull(doc);
    }

    private static async Task<JsonDocument> ParseProblemAsync(HttpResponseMessage response, string expectedType)
    {
        var json = await response.Content.ReadAsStringAsync();
        var doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.TryGetProperty("type", out var typeProp), $"Missing 'type' in {json}");
        Assert.Equal(expectedType, typeProp.GetString());
        return doc;
    }
}
