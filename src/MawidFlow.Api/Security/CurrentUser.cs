using System.Security.Claims;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Identity;

namespace MawidFlow.Api.Security;

/// <summary>
/// Reads the authenticated staff user's identity claims from the current <see cref="HttpContext"/>.
/// </summary>
public sealed class CurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public Guid? UserId =>
        IsAuthenticated && Guid.TryParse(Principal?.FindFirstValue(AuthClaimTypes.Sub), out var id)
            ? id
            : null;

    public string? Role => IsAuthenticated ? Principal?.FindFirstValue(AuthClaimTypes.Role) : null;

    public string? FullName => IsAuthenticated ? Principal?.FindFirstValue(AuthClaimTypes.Name) : null;

    public Guid? ProviderId =>
        IsAuthenticated &&
        Role == StaffRoles.Provider &&
        Guid.TryParse(Principal?.FindFirstValue(AuthClaimTypes.ProviderId), out var id)
            ? id
            : null;
}
