using System.Text.RegularExpressions;
using MawidFlow.Application.Identity;
using Xunit;

namespace MawidFlow.UnitTests.Identity;

[Trait("Category", "AuthAndSecurity")]
public sealed class RefreshTokenCryptoTests
{
    [Fact]
    public void GenerateToken_Returns43CharBase64Url_AndIsUnique()
    {
        var token1 = RefreshTokenCrypto.GenerateToken();
        var token2 = RefreshTokenCrypto.GenerateToken();

        Assert.Matches(new Regex("^[A-Za-z0-9_-]{43}$"), token1);
        Assert.Matches(new Regex("^[A-Za-z0-9_-]{43}$"), token2);
        Assert.NotEqual(token1, token2);
    }

    [Fact]
    public void Hash_IsLowercaseSha256Hex()
    {
        var hash = RefreshTokenCrypto.Hash("abc");

        Assert.Matches(new Regex("^[0-9a-f]{64}$"), hash);
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", hash);
    }
}
