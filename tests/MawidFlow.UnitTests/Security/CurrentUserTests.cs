using System.Security.Claims;
using MawidFlow.Api.Security;
using MawidFlow.Application.Identity;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace MawidFlow.UnitTests.Security;

[Trait("Category", "AuthAndSecurity")]
public sealed class CurrentUserTests
{
    private static CurrentUser CreateCurrentUser(ClaimsPrincipal? principal)
    {
        var accessor = new HttpContextAccessor
        {
            HttpContext = principal is null ? null : new DefaultHttpContext { User = principal },
        };
        return new CurrentUser(accessor);
    }

    [Fact]
    public void MapsSubNameRoleProviderId()
    {
        var userId = Guid.NewGuid();
        var providerId = Guid.NewGuid();
        var identity = new ClaimsIdentity(
        [
            new Claim(AuthClaimTypes.Sub, userId.ToString()),
            new Claim(AuthClaimTypes.Name, "Dr. Layla"),
            new Claim(AuthClaimTypes.Role, StaffRoles.Provider),
            new Claim(AuthClaimTypes.ProviderId, providerId.ToString()),
        ],
        "Bearer",
        AuthClaimTypes.Name,
        AuthClaimTypes.Role);

        var sut = CreateCurrentUser(new ClaimsPrincipal(identity));

        Assert.True(sut.IsAuthenticated);
        Assert.Equal(userId, sut.UserId);
        Assert.Equal("Dr. Layla", sut.FullName);
        Assert.Equal(StaffRoles.Provider, sut.Role);
        Assert.Equal(providerId, sut.ProviderId);
    }

    [Theory]
    [InlineData(StaffRoles.Admin)]
    [InlineData(StaffRoles.Receptionist)]
    public void IgnoresProviderIdClaim_ForNonProviderRole(string role)
    {
        var userId = Guid.NewGuid();
        var identity = new ClaimsIdentity(
        [
            new Claim(AuthClaimTypes.Sub, userId.ToString()),
            new Claim(AuthClaimTypes.Name, "Staff Member"),
            new Claim(AuthClaimTypes.Role, role),
            new Claim(AuthClaimTypes.ProviderId, Guid.NewGuid().ToString()),
        ],
        "Bearer",
        AuthClaimTypes.Name,
        AuthClaimTypes.Role);

        var sut = CreateCurrentUser(new ClaimsPrincipal(identity));

        Assert.True(sut.IsAuthenticated);
        Assert.Equal(userId, sut.UserId);
        Assert.Equal(role, sut.Role);
        Assert.Null(sut.ProviderId);
    }

    [Fact]
    public void Unauthenticated_ReturnsNulls()
    {
        var sutNoContext = CreateCurrentUser(null);
        Assert.False(sutNoContext.IsAuthenticated);
        Assert.Null(sutNoContext.UserId);
        Assert.Null(sutNoContext.ProviderId);
        Assert.Null(sutNoContext.Role);
        Assert.Null(sutNoContext.FullName);

        var sutAnon = CreateCurrentUser(new ClaimsPrincipal(new ClaimsIdentity()));
        Assert.False(sutAnon.IsAuthenticated);
        Assert.Null(sutAnon.UserId);
        Assert.Null(sutAnon.ProviderId);
        Assert.Null(sutAnon.Role);
        Assert.Null(sutAnon.FullName);
    }

    [Fact]
    public void MalformedProviderId_ReturnsNull()
    {
        var userId = Guid.NewGuid();
        var identity = new ClaimsIdentity(
        [
            new Claim(AuthClaimTypes.Sub, userId.ToString()),
            new Claim(AuthClaimTypes.Name, "Dr. Layla"),
            new Claim(AuthClaimTypes.Role, StaffRoles.Provider),
            new Claim(AuthClaimTypes.ProviderId, "not-a-guid"),
        ],
        "Bearer",
        AuthClaimTypes.Name,
        AuthClaimTypes.Role);

        var sut = CreateCurrentUser(new ClaimsPrincipal(identity));

        Assert.True(sut.IsAuthenticated);
        Assert.Equal(userId, sut.UserId);
        Assert.Null(sut.ProviderId);
    }
}
