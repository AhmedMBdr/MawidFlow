using MawidFlow.Application.Settings;
using Xunit;

namespace MawidFlow.UnitTests.Settings;

[Trait("Category", "CatalogAndSettings")]
public sealed class WcagContrastCalculatorTests
{
    [Fact]
    public void TryComputeContrastAgainstWhite_DefaultTeal_PassesAa()
    {
        var ok = WcagContrastCalculator.TryComputeContrastAgainstWhite("#0F766E", out var ratio);

        Assert.True(ok);
        Assert.InRange(ratio, 5.40, 5.50);
        Assert.True(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite("#0F766E"));
    }

    [Fact]
    public void TryComputeContrastAgainstWhite_Black_IsExactly21()
    {
        var ok = WcagContrastCalculator.TryComputeContrastAgainstWhite("#000000", out var ratio);

        Assert.True(ok);
        Assert.Equal(21.0, ratio, precision: 6);
        Assert.True(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite("#000000"));
    }

    [Fact]
    public void TryComputeContrastAgainstWhite_Boundary767676_PassesAa()
    {
        var ok = WcagContrastCalculator.TryComputeContrastAgainstWhite("#767676", out var ratio);

        Assert.True(ok);
        Assert.True(ratio >= WcagContrastCalculator.MinAaNormalTextContrast);
        Assert.InRange(ratio, 4.53, 4.56);
        Assert.True(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite("#767676"));
    }

    [Fact]
    public void TryComputeContrastAgainstWhite_Boundary777777_FailsAa()
    {
        var ok = WcagContrastCalculator.TryComputeContrastAgainstWhite("#777777", out var ratio);

        Assert.True(ok);
        Assert.True(ratio < WcagContrastCalculator.MinAaNormalTextContrast);
        Assert.InRange(ratio, 4.46, 4.49);
        Assert.False(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite("#777777"));
    }

    [Fact]
    public void TryComputeContrastAgainstWhite_White_IsExactly1_AndFailsAa()
    {
        var ok = WcagContrastCalculator.TryComputeContrastAgainstWhite("#FFFFFF", out var ratio);

        Assert.True(ok);
        Assert.Equal(1.0, ratio, precision: 6);
        Assert.False(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite("#FFFFFF"));
    }

    [Fact]
    public void TryComputeContrastAgainstWhite_LightTeal14B8A6_FailsAa()
    {
        var ok = WcagContrastCalculator.TryComputeContrastAgainstWhite("#14B8A6", out var ratio);

        Assert.True(ok);
        Assert.InRange(ratio, 2.45, 2.55);
        Assert.False(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite("#14B8A6"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0F766E")]
    [InlineData("#FFF")]
    [InlineData("#GGGGGG")]
    [InlineData("#0F766E00")]
    public void TryComputeContrastAgainstWhite_MalformedHex_ReturnsFalse(string? hex)
    {
        var ok = WcagContrastCalculator.TryComputeContrastAgainstWhite(hex, out var ratio);

        Assert.False(ok);
        Assert.Equal(0.0, ratio);
        Assert.False(WcagContrastCalculator.MeetsAaNormalTextAgainstWhite(hex));
    }
}
