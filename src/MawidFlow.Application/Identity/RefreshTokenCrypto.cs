using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MawidFlow.Application.Identity;

/// <summary>
/// Cryptographic helpers for opaque refresh-token generation and SHA-256 hashing.
/// </summary>
public static class RefreshTokenCrypto
{
    public static string GenerateToken() =>
        Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static string Hash(string rawToken)
    {
        ArgumentNullException.ThrowIfNull(rawToken);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
    }
}
