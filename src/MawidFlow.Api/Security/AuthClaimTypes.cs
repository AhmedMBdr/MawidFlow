namespace MawidFlow.Api.Security;

/// <summary>
/// Verbatim JWT claim names used for staff authentication and authorization.
/// </summary>
public static class AuthClaimTypes
{
    public const string Sub = "sub";
    public const string Role = "role";
    public const string Name = "name";
    public const string Jti = "jti";
    public const string ProviderId = "provider_id";
}
