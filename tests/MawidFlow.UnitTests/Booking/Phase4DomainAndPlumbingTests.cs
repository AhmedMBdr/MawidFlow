using System.Text.Json;
using MawidFlow.Api.Middleware;
using MawidFlow.Api.Security;
using MawidFlow.Application.Common.Options;
using MawidFlow.Domain.Common;
using MawidFlow.Domain.ValueRules;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace MawidFlow.UnitTests.Booking;

public sealed class Phase4DomainAndPlumbingTests
{
    [Fact]
    public void SlotConflict_WithAlternatives_Produces409WithExpectedTitleAndAlternativesExtension()
    {
        var alternatives = new List<SlotAlternative>
        {
            new(
                Guid.Parse("01947000-0000-7000-8000-000000000011"),
                "د. سارة",
                "Dr. Sara",
                new DateTime(2026, 12, 22, 9, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 22, 9, 30, 0, DateTimeKind.Utc))
        };

        var error = DomainErrors.SlotConflict(alternatives);

        Assert.Equal(409, error.Status);
        Assert.Equal("slot-conflict", error.Code);
        Assert.Equal("The selected time is no longer available.", error.Title);
        Assert.Equal("Another booking took this slot moments ago.", error.Detail);
        Assert.NotNull(error.Extensions);
        Assert.Same(alternatives, error.Extensions["alternatives"]);
    }

    [Fact]
    public void DomainErrors_RateLimitedAndUnauthenticated_ProduceExpectedDefaults()
    {
        var rateLimited = DomainErrors.RateLimited();
        Assert.Equal(429, rateLimited.Status);
        Assert.Equal("rate-limited", rateLimited.Code);
        Assert.Equal("Too many requests. Please retry later.", rateLimited.Detail);

        var unauthenticated = DomainErrors.Unauthenticated();
        Assert.Equal(401, unauthenticated.Status);
        Assert.Equal("unauthenticated", unauthenticated.Code);
        Assert.Equal("Authentication is required.", unauthenticated.Detail);
    }

    [Fact]
    public void RateLimitedException_Exposes429AndClampsRetryAfterSeconds()
    {
        var ex = new RateLimitedException(retryAfterSeconds: 45);
        Assert.Equal(429, ex.Error.Status);
        Assert.Equal("rate-limited", ex.Error.Code);
        Assert.Equal(45, ex.RetryAfterSeconds);

        var clamped = new RateLimitedException(retryAfterSeconds: 0);
        Assert.Equal(1, clamped.RetryAfterSeconds);
    }

    [Fact]
    public async Task GlobalExceptionHandler_WhenRateLimitedException_Writes429AndRetryAfterHeader()
    {
        var handler = new GlobalExceptionHandler(
            new FakeHostEnvironment(),
            NullLogger<GlobalExceptionHandler>.Instance);

        var ctx = new DefaultHttpContext();
        ctx.Request.Method = HttpMethods.Post;
        ctx.Request.Path = "/api/public/bookings/MWF-2026-0001/cancel";
        using var body = new MemoryStream();
        ctx.Response.Body = body;

        var handled = await handler.TryHandleAsync(
            ctx,
            new RateLimitedException(retryAfterSeconds: 45),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(429, ctx.Response.StatusCode);
        Assert.Equal("45", ctx.Response.Headers.RetryAfter.ToString());
        Assert.StartsWith("application/problem+json", ctx.Response.ContentType, StringComparison.OrdinalIgnoreCase);

        body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(body);
        var root = doc.RootElement;
        Assert.Equal("urn:mawidflow:problem:rate-limited", root.GetProperty("type").GetString());
        Assert.Equal("rate-limited", root.GetProperty("code").GetString());
        Assert.Equal(429, root.GetProperty("status").GetInt32());
    }

    [Theory]
    [InlineData("+201001234567", "***4567")]
    [InlineData("1234", "****")]
    [InlineData("12", "****")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ContactMasker_MaskPhone_MasksConsistentlyWithPiiMasker(string? phone, string expected)
    {
        Assert.Equal(expected, ContactMasker.MaskPhone(phone));
    }

    [Theory]
    [InlineData("ahmed@clinic.eg", "a***@clinic.eg")]
    [InlineData("a@b.com", "a***@b.com")]
    [InlineData("not-an-email", "***")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void ContactMasker_MaskEmail_MasksConsistentlyWithPiiMasker(string? email, string expected)
    {
        Assert.Equal(expected, ContactMasker.MaskEmail(email));
    }

    [Fact]
    public void MawidFlowOptions_PublicBaseUrl_DefaultsToEmptyString()
    {
        var options = new MawidFlowOptions();
        Assert.Equal(string.Empty, options.PublicBaseUrl);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "")]
    [InlineData("", null)]
    [InlineData("", "")]
    [InlineData("secret-cron-key", null)]
    [InlineData("secret-cron-key", "")]
    [InlineData("secret-cron-key", "wrong-cron-key!")]
    [InlineData("secret-cron-key", "short")]
    [InlineData("secret-cron-key", "secret-cron-key-too-long")]
    public void CronKeyValidator_EnsureValid_RejectsInvalidOrEmptyKeysWith401Unauthenticated(
        string? expectedKey,
        string? headerValue)
    {
        var ctx = new DefaultHttpContext();
        if (headerValue is not null)
        {
            ctx.Request.Headers[CronKeyValidator.HeaderName] = headerValue;
        }

        var ex = Assert.Throws<DomainException>(() => CronKeyValidator.EnsureValid(ctx, expectedKey));
        Assert.Equal(401, ex.Error.Status);
        Assert.Equal("unauthenticated", ex.Error.Code);
    }

    [Fact]
    public void CronKeyValidator_EnsureValid_SucceedsWhenHeaderMatchesExactSecret()
    {
        Assert.Equal("X-MWF-Cron-Key", CronKeyValidator.HeaderName);

        var ctx = new DefaultHttpContext();
        ctx.Request.Headers[CronKeyValidator.HeaderName] = "my-strong-cron-secret";

        CronKeyValidator.EnsureValid(ctx, "my-strong-cron-secret");
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "MawidFlow.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
