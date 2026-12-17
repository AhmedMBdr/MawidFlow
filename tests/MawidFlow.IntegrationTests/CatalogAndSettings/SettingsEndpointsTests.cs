using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using MawidFlow.Application.Identity;
using MawidFlow.Application.Settings;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using MawidFlow.IntegrationTests.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.CatalogAndSettings;

[Trait("Category", "CatalogAndSettings")]
public sealed class SettingsEndpointsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>, IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        await using var db = fixture.CreateDbContext();
        var entity = await db.BusinessSettings.SingleAsync(x => x.Id == 1);
        entity.NameAr = "عيادة موعد فلو";
        entity.NameEn = "MawidFlow Clinic";
        entity.LogoUrl = null;
        entity.PrimaryColor = "#0F766E";
        entity.TimeZoneId = "Africa/Cairo";
        entity.DefaultLocale = "ar";
        entity.Currency = "EGP";
        entity.WhatsAppNumber = "+201000000000";
        entity.CancellationCutoffHours = 12;
        entity.TerminologyPreset = TerminologyPreset.DoctorPatient;
        entity.UpdatedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        await db.SaveChangesAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private MawidFlowWebApplicationFactory CreateFactory() => new(fixture.ConnectionString);

    private static UpdateBusinessSettingsRequest CreateValidUpdate(uint rowVersion) =>
        new(
            NameAr: "عيادة النور",
            NameEn: "Al-Nour Clinic",
            LogoUrl: "https://cdn.example.com/logo.png",
            PrimaryColor: "#1D4ED8",
            TimeZoneId: "Africa/Cairo",
            DefaultLocale: "en",
            Currency: "EGP",
            WhatsAppNumber: "+201001234567",
            CancellationCutoffHours: 24,
            TerminologyPreset: TerminologyPreset.SpecialistClient,
            RowVersion: rowVersion);

    [Fact]
    public async Task GetPublicSettings_ReturnsSeededDefaults_AndOmitsAdminMetadata()
    {
        await using var factory = CreateFactory();
        using var client = CatalogTestData.CreateClient(factory);

        var response = await client.GetAsync("/api/public/settings");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rawJson = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(rawJson);
        Assert.False(doc.RootElement.TryGetProperty("rowVersion", out _));
        Assert.False(doc.RootElement.TryGetProperty("updatedAtUtc", out _));

        var payload = JsonSerializer.Deserialize<PublicSettingsResponse>(rawJson, CatalogTestData.JsonOptions);
        Assert.NotNull(payload);
        Assert.Equal("#0F766E", payload.PrimaryColor);
        Assert.Equal("Africa/Cairo", payload.TimeZoneId);
        Assert.Equal("EGP", payload.Currency);
        Assert.Equal(TerminologyPreset.DoctorPatient, payload.TerminologyPreset);
    }

    [Fact]
    public async Task PublicSettings_UsesMemoryCache_AndEvictsImmediatelyOnAdminUpdate()
    {
        await using var factory = CreateFactory();
        using var publicClient = CatalogTestData.CreateClient(factory);
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var _ = adminClient;

        // 1. Populate IMemoryCache
        var initial = await publicClient.GetFromJsonAsync<PublicSettingsResponse>(
            "/api/public/settings",
            CatalogTestData.JsonOptions);
        Assert.NotNull(initial);
        Assert.Equal("MawidFlow Clinic", initial.NameEn);

        // 2. Mutate NameEn directly in PostgreSQL bypassing the service/cache
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.BusinessSettings.SingleAsync(x => x.Id == 1);
            entity.NameEn = "Direct DB Mutation";
            await db.SaveChangesAsync();
        }

        // 3. Second public GET still returns cached value
        var cached = await publicClient.GetFromJsonAsync<PublicSettingsResponse>(
            "/api/public/settings",
            CatalogTestData.JsonOptions);
        Assert.NotNull(cached);
        Assert.Equal("MawidFlow Clinic", cached.NameEn);

        // 4. Admin GET retrieves authoritative RowVersion, then PUT updates settings
        var adminCurrent = await adminClient.GetFromJsonAsync<AdminSettingsResponse>(
            "/api/admin/settings",
            CatalogTestData.JsonOptions);
        Assert.NotNull(adminCurrent);

        var updateResponse = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            CreateValidUpdate(adminCurrent.RowVersion),
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, updateResponse.StatusCode);

        // 5. Next public GET immediately reflects updated values on the very first call
        var refreshed = await publicClient.GetFromJsonAsync<PublicSettingsResponse>(
            "/api/public/settings",
            CatalogTestData.JsonOptions);
        Assert.NotNull(refreshed);
        Assert.Equal("Al-Nour Clinic", refreshed.NameEn);
        Assert.Equal("#1D4ED8", refreshed.PrimaryColor);
        Assert.Equal(TerminologyPreset.SpecialistClient, refreshed.TerminologyPreset);
    }

    [Fact]
    public async Task PutAdminSettings_WithStaleRowVersion_Returns409ConcurrencyConflict_EvenWithIdenticalFields()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var _ = adminClient;

        var initial = await adminClient.GetFromJsonAsync<AdminSettingsResponse>(
            "/api/admin/settings",
            CatalogTestData.JsonOptions);
        Assert.NotNull(initial);
        var staleRowVersion = initial.RowVersion;

        // First PUT succeeds and advances xmin
        var firstPayload = CreateValidUpdate(staleRowVersion);
        var firstResponse = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            firstPayload,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);

        var updated = await firstResponse.Content.ReadFromJsonAsync<AdminSettingsResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.NotEqual(staleRowVersion, updated.RowVersion);

        // Second PUT with stale rowVersion and MODIFIED fields -> 409 concurrency-conflict
        var staleModified = firstPayload with { NameEn = "Another Clinic", RowVersion = staleRowVersion };
        var modifiedConflict = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            staleModified,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, modifiedConflict.StatusCode);
        await AssertProblemCodeAsync(modifiedConflict, "concurrency-conflict");

        // Third PUT with stale rowVersion and IDENTICAL fields to current DB state -> STILL 409 concurrency-conflict
        var staleIdentical = firstPayload with { RowVersion = staleRowVersion };
        var identicalConflict = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            staleIdentical,
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.Conflict, identicalConflict.StatusCode);
        await AssertProblemCodeAsync(identicalConflict, "concurrency-conflict");
    }

    [Fact]
    public async Task PutAdminSettings_EnforcesWcagContrastAndFr061Validation()
    {
        await using var factory = CreateFactory();
        var (adminClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Admin);
        using var _ = adminClient;

        var current = await adminClient.GetFromJsonAsync<AdminSettingsResponse>(
            "/api/admin/settings",
            CatalogTestData.JsonOptions);
        Assert.NotNull(current);

        // #777777 fails WCAG 2.2 AA contrast (~4.48 < 4.5)
        var lowContrastResp = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            CreateValidUpdate(current.RowVersion) with { PrimaryColor = "#777777" },
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, lowContrastResp.StatusCode);
        await AssertValidationErrorAsync(lowContrastResp, "primaryColor", "COLOR_CONTRAST_LOW");

        // Invalid timezone
        var badTzResp = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            CreateValidUpdate(current.RowVersion) with { TimeZoneId = "Mars/Olympus" },
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badTzResp.StatusCode);
        await AssertValidationErrorAsync(badTzResp, "timeZoneId", "TIMEZONE_INVALID");

        // Non-HTTPS logo URL
        var badLogoResp = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            CreateValidUpdate(current.RowVersion) with { LogoUrl = "http://example.com/logo.png" },
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.BadRequest, badLogoResp.StatusCode);
        await AssertValidationErrorAsync(badLogoResp, "logoUrl", "LOGO_URL_INVALID");

        // #767676 passes WCAG 2.2 AA contrast (~4.54 >= 4.5)
        var boundaryPassResp = await adminClient.PutAsJsonAsync(
            "/api/admin/settings",
            CreateValidUpdate(current.RowVersion) with { PrimaryColor = "#767676" },
            CatalogTestData.JsonOptions);
        Assert.Equal(HttpStatusCode.OK, boundaryPassResp.StatusCode);
        var updated = await boundaryPassResp.Content.ReadFromJsonAsync<AdminSettingsResponse>(CatalogTestData.JsonOptions);
        Assert.NotNull(updated);
        Assert.Equal("#767676", updated.PrimaryColor);
    }

    [Fact]
    public async Task AdminSettingsEndpoints_EnforceAdminOnlyRbac()
    {
        await using var factory = CreateFactory();

        // Unauthenticated -> 401
        using var anonClient = CatalogTestData.CreateClient(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonClient.GetAsync("/api/admin/settings")).StatusCode);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            (await anonClient.PutAsJsonAsync("/api/admin/settings", CreateValidUpdate(1u), CatalogTestData.JsonOptions)).StatusCode);

        // Receptionist -> 403
        var (receptionistClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(factory, StaffRoles.Receptionist);
        using (receptionistClient)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await receptionistClient.GetAsync("/api/admin/settings")).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await receptionistClient.PutAsJsonAsync("/api/admin/settings", CreateValidUpdate(1u), CatalogTestData.JsonOptions)).StatusCode);
        }

        // Provider -> 403
        var (providerClient, _, _) = await CatalogTestData.CreateAuthenticatedClientAsync(
            factory,
            StaffRoles.Provider,
            link: ProviderLink.Active);
        using (providerClient)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await providerClient.GetAsync("/api/admin/settings")).StatusCode);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                (await providerClient.PutAsJsonAsync("/api/admin/settings", CreateValidUpdate(1u), CatalogTestData.JsonOptions)).StatusCode);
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
