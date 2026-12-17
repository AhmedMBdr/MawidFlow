using System.Text.RegularExpressions;
using MawidFlow.Domain.ValueRules;
using Xunit;

namespace MawidFlow.UnitTests.Domain;

public sealed class ReferenceCodeGeneratorTests
{
    private readonly ReferenceCodeGenerator _sut = new();

    [Fact]
    public void Generate_500Codes_MatchPatternAndSuffixRangeAndAreNotConstant()
    {
        var utcNow = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);
        var regex = new Regex(@"^MWF-[0-9]{4}-[0-9]{4}$", RegexOptions.CultureInvariant);
        var codes = new HashSet<string>(StringComparer.Ordinal);

        for (var i = 0; i < 500; i++)
        {
            var code = _sut.Generate(utcNow, TimeZoneInfo.Utc);
            Assert.Matches(regex, code);

            var suffix = int.Parse(code[^4..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.InRange(suffix, 1000, 9999);
            codes.Add(code);
        }

        Assert.True(codes.Count > 1, "Expected cryptographically random codes with more than 1 distinct value.");
    }

    [Fact]
    public void Generate_UtcNewYearsEveCrossover_UsesBusinessLocalYear()
    {
        var instantUtc = new DateTime(2026, 12, 31, 22, 30, 0, DateTimeKind.Utc);
        var cairoTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Africa/Cairo");

        var cairoCode = _sut.Generate(instantUtc, cairoTimeZone);
        var utcCode = _sut.Generate(instantUtc, TimeZoneInfo.Utc);

        Assert.StartsWith("MWF-2027-", cairoCode, StringComparison.Ordinal);
        Assert.StartsWith("MWF-2026-", utcCode, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    public void Generate_NonUtcDateTime_ThrowsArgumentException(DateTimeKind kind)
    {
        var nonUtc = new DateTime(2026, 6, 15, 10, 0, 0, kind);

        Assert.Throws<ArgumentException>(() => _sut.Generate(nonUtc, TimeZoneInfo.Utc));
    }

    [Fact]
    public void Generate_NullTimeZone_ThrowsArgumentNullException()
    {
        var utcNow = new DateTime(2026, 6, 15, 10, 0, 0, DateTimeKind.Utc);

        Assert.Throws<ArgumentNullException>(() => _sut.Generate(utcNow, null!));
    }

    [Theory]
    [InlineData(999)]
    [InlineData(10000)]
    public void GenerateForYear_OutOfRangeYear_ThrowsArgumentOutOfRangeException(int year)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => _sut.GenerateForYear(year));
    }

    [Theory]
    [InlineData(1000)]
    [InlineData(9999)]
    public void GenerateForYear_BoundaryYears_Succeed(int year)
    {
        var code = _sut.GenerateForYear(year);

        Assert.True(ReferenceCodeGenerator.IsValid(code));
        Assert.StartsWith($"MWF-{year:D4}-", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MWF-2026-1000", true)]
    [InlineData("MWF-26-1000", false)]
    [InlineData("MWF-2026-12345", false)]
    [InlineData("MWF-2026-999", false)]
    [InlineData("ABC-2026-1000", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    public void IsValid_ValidatesExpectedPattern(string? code, bool expected)
    {
        Assert.Equal(expected, ReferenceCodeGenerator.IsValid(code));
    }
}
