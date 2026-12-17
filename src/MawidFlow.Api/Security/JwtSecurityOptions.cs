namespace MawidFlow.Api.Security;

/// <summary>
/// JWT signing and validation configuration bound from the <c>Jwt</c> section.
/// </summary>
public sealed class JwtSecurityOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = string.Empty;
    public string Audience { get; set; } = string.Empty;
    public string SigningKey { get; set; } = string.Empty;
}
