using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using MawidFlow.Application.Identity;
using MawidFlow.Infrastructure.Identity;
using MawidFlow.Infrastructure.Persistence;
using MawidFlow.IntegrationTests.Fixtures;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace MawidFlow.IntegrationTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class AuthEndpointsTests(PostgresTestFixture fixture)
    : IClassFixture<PostgresTestFixture>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private MawidFlowWebApplicationFactory CreateFactory(string environmentName = "Development") =>
        new(fixture.ConnectionString, environmentName: environmentName);

    private static HttpClient CreateClient(MawidFlowWebApplicationFactory factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });

    private static string ExtractCookieValue(HttpResponseMessage response, string cookieName = "mwf_rt")
    {
        Assert.True(response.Headers.TryGetValues("Set-Cookie", out var setCookies));
        var match = setCookies.FirstOrDefault(v =>
            v.StartsWith($"{cookieName}=", StringComparison.OrdinalIgnoreCase));
        Assert.NotNull(match);

        var valuePart = match.Split(';')[0];
        var eqIdx = valuePart.IndexOf('=');
        Assert.True(eqIdx >= 0);
        return Uri.UnescapeDataString(valuePart[(eqIdx + 1)..]);
    }

    private static string? FindSetCookieHeader(HttpResponseMessage response, string cookieName = "mwf_rt")
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var setCookies))
        {
            return null;
        }

        return setCookies.FirstOrDefault(v =>
            v.StartsWith($"{cookieName}=", StringComparison.OrdinalIgnoreCase));
    }

    private static HttpRequestMessage CreateRefreshRequest(string? cookieValue, string? requestedWith = "mawidflow")
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh");
        if (cookieValue is not null)
        {
            req.Headers.Add("Cookie", $"mwf_rt={cookieValue}");
        }

        if (requestedWith is not null)
        {
            req.Headers.Add("X-Requested-With", requestedWith);
        }

        return req;
    }

    [Fact]
    public async Task Login_Admin_Returns200_WithHs256Claims_AndHardenedCookie()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var before = DateTime.UtcNow;
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        var after = DateTime.UtcNow;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        Assert.NotNull(auth);
        Assert.InRange(auth.ExpiresAtUtc, before.AddMinutes(14), after.AddMinutes(16));
        Assert.Equal(seeded.Id, auth.User.Id);
        Assert.Equal("Admin", auth.User.Role);
        Assert.Null(auth.User.ProviderId);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(auth.AccessToken);
        Assert.Equal("HS256", jwt.Header.Alg);
        Assert.Equal(seeded.Id.ToString(), jwt.Claims.FirstOrDefault(c => c.Type == "sub")?.Value);
        Assert.Equal("Admin", jwt.Claims.FirstOrDefault(c => c.Type == "role")?.Value);
        Assert.False(string.IsNullOrWhiteSpace(jwt.Claims.FirstOrDefault(c => c.Type == "name")?.Value));
        Assert.False(string.IsNullOrWhiteSpace(jwt.Claims.FirstOrDefault(c => c.Type == "jti")?.Value));

        var setCookie = FindSetCookieHeader(response);
        Assert.NotNull(setCookie);
        var lower = setCookie.ToLowerInvariant();
        Assert.Contains("mwf_rt=", lower);
        Assert.Contains("httponly", lower);
        Assert.Contains("secure", lower);
        Assert.Contains("samesite=strict", lower);
        Assert.Contains("path=/api/auth", lower);
        Assert.Contains("max-age=604800", lower);

        var rawCookie = ExtractCookieValue(response);
        var expectedHash = RefreshTokenCrypto.Hash(rawCookie);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.RefreshTokens.AnyAsync(t => t.TokenHash == expectedHash));
        Assert.False(await db.RefreshTokens.AnyAsync(t => t.TokenHash == rawCookie));
    }

    [Fact]
    public async Task Login_LinkedProvider_JwtCarriesProviderId()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(
            factory.Services,
            StaffRoles.Provider,
            link: ProviderLink.Active);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        Assert.NotNull(auth);
        Assert.Equal(seeded.ProviderId, auth.User.ProviderId);

        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(auth.AccessToken);
        Assert.Equal(seeded.ProviderId.ToString(), jwt.Claims.FirstOrDefault(c => c.Type == "provider_id")?.Value);
    }

    [Fact]
    public async Task Login_EmailIsCaseInsensitive()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Receptionist);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(seeded.Email.ToUpperInvariant(), seeded.Password));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_FiveFailures_ThenCorrectPassword_Returns401_WithIdenticalBodies()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var details = new List<string?>();
        for (var i = 0; i < 5; i++)
        {
            var resp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, "WrongPass1!"));
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            Assert.Equal("invalid-credentials", doc.RootElement.GetProperty("code").GetString());
            details.Add(doc.RootElement.GetProperty("detail").GetString());
        }

        var sixthResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        Assert.Equal(HttpStatusCode.Unauthorized, sixthResp.StatusCode);
        using (var doc = JsonDocument.Parse(await sixthResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("invalid-credentials", doc.RootElement.GetProperty("code").GetString());
            details.Add(doc.RootElement.GetProperty("detail").GetString());
        }

        Assert.Single(details.Distinct());

        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByIdAsync(seeded.Id.ToString());
        Assert.NotNull(user);
        Assert.NotNull(user.LockoutEnd);
        Assert.True(user.LockoutEnd > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Login_UnknownEmail_BodyMatchesWrongPasswordBody()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var unknownResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest($"unknown-{Guid.NewGuid():N}@mawidflow.test", seeded.Password));
        var wrongResp = await client.PostAsJsonAsync(
            "/api/auth/login",
            new LoginRequest(seeded.Email, "WrongPass1!"));

        Assert.Equal(HttpStatusCode.Unauthorized, unknownResp.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongResp.StatusCode);

        using var unknownDoc = JsonDocument.Parse(await unknownResp.Content.ReadAsStringAsync());
        using var wrongDoc = JsonDocument.Parse(await wrongResp.Content.ReadAsStringAsync());

        string[] keys = ["type", "title", "status", "detail", "instance", "code"];
        foreach (var key in keys)
        {
            Assert.Equal(
                wrongDoc.RootElement.GetProperty(key).ToString(),
                unknownDoc.RootElement.GetProperty(key).ToString());
        }
    }

    [Fact]
    public async Task Login_ParallelWrongPasswords_AllReturn401()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var tasks = Enumerable.Range(0, 8).Select(_ =>
            client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, "WrongPass1!")));
        var responses = await Task.WhenAll(tasks);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode));
    }

    [Fact]
    public async Task Login_UnlinkedProvider_Returns403Forbidden_WithoutCookie()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(
            factory.Services,
            StaffRoles.Provider,
            link: ProviderLink.None);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(FindSetCookieHeader(response));

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Account not linked to an active provider", doc.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Login_ProviderLinkedToInactiveProvider_Returns403()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(
            factory.Services,
            StaffRoles.Provider,
            link: ProviderLink.Inactive);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Null(FindSetCookieHeader(response));
    }

    [Fact]
    public async Task Login_DeactivatedUser_Returns401InvalidCredentials()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(
            factory.Services,
            StaffRoles.Admin,
            isActive: false);
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("invalid-credentials", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Login_InvalidEmail_Returns400_WithStableKey()
    {
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("not-an-email", "Passw0rd!"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var emailErrors = doc.RootElement.GetProperty("errors").GetProperty("email");
        Assert.Equal("EMAIL_INVALID", emailErrors[0].GetString());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("")]
    public async Task Login_MalformedOrEmptyJson_InProduction_Returns400ProblemDetails(string rawBody)
    {
        await using var factory = CreateFactory(environmentName: "Production");
        using var client = CreateClient(factory);

        using var content = new StringContent(rawBody, Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/auth/login", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("validation-failed", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Login_BodyOver64KB_Returns413()
    {
        await using var factory = CreateFactory(environmentName: "Production");
        using var client = CreateClient(factory);

        var oversizedPassword = new string('a', 66_000);
        var json = JsonSerializer.Serialize(new { email = "admin@mawidflow.test", password = oversizedPassword });
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        var response = await client.PostAsync("/api/auth/login", content);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Refresh_WithCookieAndHeader_RotatesWithinFamily()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        Assert.Equal(HttpStatusCode.OK, loginResp.StatusCode);
        var oldCookie = ExtractCookieValue(loginResp);

        using var refreshReq = CreateRefreshRequest(oldCookie);
        var refreshResp = await client.SendAsync(refreshReq);
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);
        var newCookie = ExtractCookieValue(refreshResp);
        Assert.NotEqual(oldCookie, newCookie);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var oldRow = await db.RefreshTokens.SingleAsync(t => t.TokenHash == RefreshTokenCrypto.Hash(oldCookie));
        var newRow = await db.RefreshTokens.SingleAsync(t => t.TokenHash == RefreshTokenCrypto.Hash(newCookie));

        Assert.NotNull(oldRow.RevokedAtUtc);
        Assert.Equal(newRow.Id, oldRow.ReplacedByTokenId);
        Assert.Equal(oldRow.FamilyId, newRow.FamilyId);
        Assert.Null(newRow.RevokedAtUtc);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("XMLHttpRequest")]
    public async Task Refresh_MissingOrWrongXRequestedWith_Returns401_AndKeepsTokenValid(string? headerValue)
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        var cookie = ExtractCookieValue(loginResp);

        using var badReq = CreateRefreshRequest(cookie, requestedWith: headerValue);
        var badResp = await client.SendAsync(badReq);
        Assert.Equal(HttpStatusCode.Unauthorized, badResp.StatusCode);
        using (var doc = JsonDocument.Parse(await badResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("refresh-token-invalid", doc.RootElement.GetProperty("code").GetString());
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.RefreshTokens.SingleAsync(t => t.TokenHash == RefreshTokenCrypto.Hash(cookie));
            Assert.Null(row.RevokedAtUtc);
        }

        using var goodReq = CreateRefreshRequest(cookie);
        var goodResp = await client.SendAsync(goodReq);
        Assert.Equal(HttpStatusCode.OK, goodResp.StatusCode);
    }

    [Fact]
    public async Task Refresh_ReusedRotatedToken_Returns401_AndRevokesEntireFamily()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        var tokenA = ExtractCookieValue(loginResp);

        using var refreshBReq = CreateRefreshRequest(tokenA);
        var refreshBResp = await client.SendAsync(refreshBReq);
        Assert.Equal(HttpStatusCode.OK, refreshBResp.StatusCode);
        var tokenB = ExtractCookieValue(refreshBResp);

        using var reuseAReq = CreateRefreshRequest(tokenA);
        var reuseAResp = await client.SendAsync(reuseAReq);
        Assert.Equal(HttpStatusCode.Unauthorized, reuseAResp.StatusCode);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rowA = await db.RefreshTokens.SingleAsync(t => t.TokenHash == RefreshTokenCrypto.Hash(tokenA));
            var unrevokedInFamily = await db.RefreshTokens
                .Where(t => t.FamilyId == rowA.FamilyId && t.RevokedAtUtc == null)
                .CountAsync();
            Assert.Equal(0, unrevokedInFamily);
        }

        using var useBReq = CreateRefreshRequest(tokenB);
        var useBResp = await client.SendAsync(useBReq);
        Assert.Equal(HttpStatusCode.Unauthorized, useBResp.StatusCode);
    }

    [Fact]
    public async Task Refresh_ConcurrentSameToken_ExactlyOneSucceeds_AndFamilyRevoked()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        var cookie = ExtractCookieValue(loginResp);

        using var req1 = CreateRefreshRequest(cookie);
        using var req2 = CreateRefreshRequest(cookie);
        var responses = await Task.WhenAll(client.SendAsync(req1), client.SendAsync(req2));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.RefreshTokens.SingleAsync(t => t.TokenHash == RefreshTokenCrypto.Hash(cookie));
        var unrevoked = await db.RefreshTokens
            .Where(t => t.FamilyId == row.FamilyId && t.RevokedAtUtc == null)
            .CountAsync();
        Assert.Equal(0, unrevoked);
    }

    [Fact]
    public async Task Refresh_AfterUserDeactivated_Returns401()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        var cookie = ExtractCookieValue(loginResp);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == seeded.Id);
            user.IsActive = false;
            await db.SaveChangesAsync();
        }

        using var refreshReq = CreateRefreshRequest(cookie);
        var refreshResp = await client.SendAsync(refreshReq);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshResp.StatusCode);
    }

    [Fact]
    public async Task Refresh_NoCookie_Returns401()
    {
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        using var req = CreateRefreshRequest(cookieValue: null);
        var resp = await client.SendAsync(req);

        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
    }

    [Fact]
    public async Task Logout_RevokesToken_ClearsCookie_ThenRefreshReturns401()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(factory.Services, StaffRoles.Admin);
        using var client = CreateClient(factory);

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        var cookie = ExtractCookieValue(loginResp);

        using var logoutReq = new HttpRequestMessage(HttpMethod.Post, "/api/auth/logout");
        logoutReq.Headers.Add("Cookie", $"mwf_rt={cookie}");
        var logoutResp = await client.SendAsync(logoutReq);

        Assert.Equal(HttpStatusCode.NoContent, logoutResp.StatusCode);
        var setCookie = FindSetCookieHeader(logoutResp);
        Assert.NotNull(setCookie);
        var lower = setCookie.ToLowerInvariant();
        Assert.Contains("mwf_rt=", lower);
        Assert.Contains("expires=thu, 01 jan 1970", lower);
        Assert.Contains("path=/api/auth", lower);

        using var refreshReq = CreateRefreshRequest(cookie);
        var refreshResp = await client.SendAsync(refreshReq);
        Assert.Equal(HttpStatusCode.Unauthorized, refreshResp.StatusCode);
    }

    [Fact]
    public async Task Logout_WithoutCookie_Returns204()
    {
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var resp = await client.PostAsync("/api/auth/logout", content: null);

        Assert.Equal(HttpStatusCode.NoContent, resp.StatusCode);
    }

    [Fact]
    public async Task Me_WithBearer_ReturnsIdFullNameRoleProviderId()
    {
        await using var factory = CreateFactory();
        var seeded = await IdentityTestData.CreateUserAsync(
            factory.Services,
            StaffRoles.Provider,
            link: ProviderLink.Active);
        using var client = CreateClient(factory);

        var loginResp = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(seeded.Email, seeded.Password));
        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        Assert.NotNull(auth);

        using var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        var meResp = await client.SendAsync(meReq);

        Assert.Equal(HttpStatusCode.OK, meResp.StatusCode);
        var me = await meResp.Content.ReadFromJsonAsync<AuthUserResponse>(JsonOptions);
        Assert.NotNull(me);
        Assert.Equal(seeded.Id, me.Id);
        Assert.Equal($"Staff {StaffRoles.Provider}", me.FullName);
        Assert.Equal(StaffRoles.Provider, me.Role);
        Assert.Equal(seeded.ProviderId, me.ProviderId);
    }

    [Fact]
    public async Task Me_WithoutOrTamperedToken_Returns401Unauthenticated()
    {
        await using var factory = CreateFactory();
        using var client = CreateClient(factory);

        var noTokenResp = await client.GetAsync("/api/auth/me");
        Assert.Equal(HttpStatusCode.Unauthorized, noTokenResp.StatusCode);
        Assert.Contains("Bearer", noTokenResp.Headers.WwwAuthenticate.ToString());
        using (var doc = JsonDocument.Parse(await noTokenResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("unauthenticated", doc.RootElement.GetProperty("code").GetString());
        }

        using var tamperedReq = new HttpRequestMessage(HttpMethod.Get, "/api/auth/me");
        tamperedReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "not.a.valid.jwt");
        var tamperedResp = await client.SendAsync(tamperedReq);
        Assert.Equal(HttpStatusCode.Unauthorized, tamperedResp.StatusCode);
        Assert.Contains("Bearer", tamperedResp.Headers.WwwAuthenticate.ToString());
        using (var doc = JsonDocument.Parse(await tamperedResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("unauthenticated", doc.RootElement.GetProperty("code").GetString());
        }
    }
}
