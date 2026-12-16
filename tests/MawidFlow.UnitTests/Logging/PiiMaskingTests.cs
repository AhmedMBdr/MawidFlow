using System.Globalization;
using MawidFlow.Api.Logging;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Formatting.Display;
using Xunit;

namespace MawidFlow.UnitTests.Logging;

public sealed class PiiMaskingTests
{
    [Theory]
    [InlineData("+201012345678", "***5678")]
    [InlineData("12", "****")]
    [InlineData("1234", "****")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void MaskPhone_MasksAllButLastFourOrHandlesShortAndEmpty(string? input, string expected)
    {
        var result = PiiMasker.MaskPhone(input);
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("ahmed@example.com", "a***@example.com")]
    [InlineData("a@b.com", "a***@b.com")]
    [InlineData("not-an-email", "***")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void MaskEmail_PreservesFirstCharAndDomainOrHandlesMalformed(string? input, string expected)
    {
        var result = PiiMasker.MaskEmail(input);
        Assert.Equal(expected, result);
    }

    [Fact]
    public void DestructuringPolicyAndEnricher_MaskPiiAndRedactSecrets_InStructuredPayload()
    {
        var sink = new InMemorySink();
        using var logger = new LoggerConfiguration()
            .Destructure.With<PiiMaskingDestructuringPolicy>()
            .Enrich.With<PiiMaskingEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();

        logger.Information("Booking {@Payload}", new
        {
            PhoneNormalized = "+201012345678",
            Email = "sara@clinic.eg",
            Password = "Secret!",
            AccessToken = "jwt.raw.token",
            FullName = "Sara"
        });

        var rendered = sink.RenderLast();

        Assert.Contains("***5678", rendered, StringComparison.Ordinal);
        Assert.Contains("s***@clinic.eg", rendered, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", rendered, StringComparison.Ordinal);
        Assert.Contains("Sara", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("+201012345678", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("sara@clinic.eg", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret!", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("jwt.raw.token", rendered, StringComparison.Ordinal);
    }

    [Fact]
    public void Enricher_MasksPiiAndRedactsSecrets_InTopLevelLogProperties()
    {
        var sink = new InMemorySink();
        using var logger = new LoggerConfiguration()
            .Destructure.With<PiiMaskingDestructuringPolicy>()
            .Enrich.With<PiiMaskingEnricher>()
            .WriteTo.Sink(sink)
            .CreateLogger();

        logger.Information(
            "Auth attempt for {Email} / {Phone} with {RefreshToken}",
            "sara@clinic.eg",
            "+201012345678",
            "raw.refresh.token");

        var rendered = sink.RenderLast();

        Assert.Contains("***5678", rendered, StringComparison.Ordinal);
        Assert.Contains("s***@clinic.eg", rendered, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("+201012345678", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("sara@clinic.eg", rendered, StringComparison.Ordinal);
        Assert.DoesNotContain("raw.refresh.token", rendered, StringComparison.Ordinal);
    }

    private sealed class InMemorySink : ILogEventSink
    {
        private readonly List<LogEvent> _events = [];
        private readonly MessageTemplateTextFormatter _formatter =
            new("{Message:lj} {Properties:j}", CultureInfo.InvariantCulture);

        public void Emit(LogEvent logEvent) => _events.Add(logEvent);

        public string RenderLast()
        {
            Assert.NotEmpty(_events);
            using var writer = new StringWriter(CultureInfo.InvariantCulture);
            _formatter.Format(_events[^1], writer);
            return writer.ToString();
        }
    }
}
