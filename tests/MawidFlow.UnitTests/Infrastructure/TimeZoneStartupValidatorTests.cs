using MawidFlow.Infrastructure.Time;
using Xunit;

namespace MawidFlow.UnitTests.Infrastructure;

public sealed class TimeZoneStartupValidatorTests
{
    private readonly TimeZoneStartupValidator _validator = new();

    [Theory]
    [InlineData("Africa/Cairo")]
    [InlineData("Asia/Riyadh")]
    public void ResolveOrThrow_ValidIanaTimeZone_ReturnsTimeZoneInfo(string timeZoneId)
    {
        TimeZoneInfo result = _validator.ResolveOrThrow(timeZoneId);

        Assert.NotNull(result);
        Assert.Equal(timeZoneId, result.Id);
        Assert.True(_validator.IsValidIanaTimeZone(timeZoneId));
    }

    [Theory]
    [InlineData("Mars/Olympus")]
    [InlineData("")]
    public void ResolveOrThrow_InvalidTimeZone_ThrowsInvalidOperationExceptionWithId(string timeZoneId)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => _validator.ResolveOrThrow(timeZoneId));

        Assert.Contains(timeZoneId, ex.Message, StringComparison.Ordinal);
        Assert.False(_validator.IsValidIanaTimeZone(timeZoneId));
    }
}
