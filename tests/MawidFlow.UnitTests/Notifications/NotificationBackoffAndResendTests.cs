using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace MawidFlow.UnitTests.Notifications;

public sealed class NotificationBackoffAndResendTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    [InlineData(2, 5)]
    [InlineData(3, 30)]
    [InlineData(4, 120)]
    [InlineData(5, 360)]
    [InlineData(6, 360)]
    [InlineData(25, 360)]
    public void GetDelay_ReturnsExpectedBackoffMinutesClampedToSixHours(int attemptNumber, int expectedMinutes)
    {
        var delay = NotificationBackoff.GetDelay(attemptNumber);

        Assert.Equal(TimeSpan.FromMinutes(expectedMinutes), delay);
    }

    [Fact]
    public void NotificationListQuery_DefaultsToFirstPageWithSize25()
    {
        var query = new NotificationListQuery(null, null, null, null);

        Assert.Equal(1, query.Page);
        Assert.Equal(25, query.PageSize);
    }

    [Fact]
    public void ResendOptions_HasExpectedDefaults()
    {
        var options = new ResendOptions();

        Assert.Equal("Resend", ResendOptions.SectionName);
        Assert.Equal("https://api.resend.com/", options.BaseUrl);
        Assert.Empty(options.DemoAllowlist);
    }

    [Theory]
    [InlineData("allowed@mawidflow.test", true)]
    [InlineData("  ALLOWED@MAWIDFLOW.TEST  ", true)]
    [InlineData("second@example.com", true)]
    [InlineData("THIRD@EXAMPLE.COM", true)]
    [InlineData("fourth@example.com", true)]
    [InlineData("other@example.com", false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    public void ResendOptions_IsAllowlisted_MatchesCaseInsensitivelyAcrossArrayAndDelimitedEntries(
        string recipient,
        bool expected)
    {
        var options = new ResendOptions
        {
            DemoAllowlist =
            [
                "Allowed@MawidFlow.Test",
                "second@example.com, Third@Example.com; fourth@example.com"
            ]
        };

        Assert.Equal(expected, options.IsAllowlisted(recipient));
    }

    [Fact]
    public async Task ResendEmailSender_SendAsync_PostsExpectedPayloadAndParsesProviderMessageId()
    {
        HttpRequestMessage? capturedRequest = null;
        string? capturedBody = null;
        var handler = new FakeHttpMessageHandler(async (req, ct) =>
        {
            capturedRequest = req;
            capturedBody = await req.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"id\":\"re_123\"}", Encoding.UTF8, "application/json")
            };
        });

        using var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.resend.com/")
        };

        var options = Options.Create(new ResendOptions
        {
            ApiKey = "re_test_secret_key",
            FromAddress = "bookings@clinic.example"
        });

        var sut = new ResendEmailSender(httpClient, options, NullLogger<ResendEmailSender>.Instance);

        var result = await sut.SendAsync(
            new EmailMessage("patient@example.com", "Booking Received", "<p>Hello</p>"),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("re_123", result.ProviderMessageId);
        Assert.Null(result.Error);

        Assert.NotNull(capturedRequest);
        Assert.Equal(HttpMethod.Post, capturedRequest.Method);
        Assert.Equal("https://api.resend.com/emails", capturedRequest.RequestUri?.ToString());
        Assert.Equal(new AuthenticationHeaderValue("Bearer", "re_test_secret_key"), capturedRequest.Headers.Authorization);

        using var json = JsonDocument.Parse(capturedBody!);
        var root = json.RootElement;
        Assert.Equal("bookings@clinic.example", root.GetProperty("from").GetString());
        Assert.Equal("patient@example.com", root.GetProperty("to")[0].GetString());
        Assert.Equal("Booking Received", root.GetProperty("subject").GetString());
        Assert.Equal("<p>Hello</p>", root.GetProperty("html").GetString());
    }

    [Fact]
    public async Task ResendEmailSender_SendAsync_Http500_ReturnsTruncatedErrorWithoutThrowingOrLeakingApiKey()
    {
        const string secretKey = "re_super_secret_api_key_999";
        var longBody = $"{secretKey} " + new string('x', 1500);
        var handler = new FakeHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)
            {
                Content = new StringContent(longBody, Encoding.UTF8, "text/plain")
            }));

        using var httpClient = new HttpClient(handler);
        var logger = new ListLogger<ResendEmailSender>();
        var options = Options.Create(new ResendOptions
        {
            ApiKey = secretKey,
            FromAddress = "bookings@clinic.example"
        });

        var sut = new ResendEmailSender(httpClient, options, logger);

        var result = await sut.SendAsync(
            new EmailMessage("patient@example.com", "Subject", "<p>Body</p>"),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.ProviderMessageId);
        Assert.NotNull(result.Error);
        Assert.InRange(result.Error.Length, 1, 1000);
        Assert.DoesNotContain(secretKey, result.Error, StringComparison.Ordinal);
        Assert.All(logger.Entries, entry =>
            Assert.DoesNotContain(secretKey, entry.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task ResendEmailSender_SendAsync_TaskCanceledException_ReturnsTruncatedErrorWithoutThrowingOrLeakingApiKey()
    {
        const string secretKey = "re_super_secret_timeout_key";
        var longMessage = $"{secretKey} timeout " + new string('t', 1500);
        var handler = new FakeHttpMessageHandler((_, _) =>
            throw new TaskCanceledException(longMessage));

        using var httpClient = new HttpClient(handler);
        var logger = new ListLogger<ResendEmailSender>();
        var options = Options.Create(new ResendOptions
        {
            ApiKey = secretKey,
            FromAddress = "bookings@clinic.example"
        });

        var sut = new ResendEmailSender(httpClient, options, logger);

        var result = await sut.SendAsync(
            new EmailMessage("patient@example.com", "Subject", "<p>Body</p>"),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Null(result.ProviderMessageId);
        Assert.NotNull(result.Error);
        Assert.InRange(result.Error.Length, 1, 1000);
        Assert.DoesNotContain(secretKey, result.Error, StringComparison.Ordinal);
        Assert.All(logger.Entries, entry =>
            Assert.DoesNotContain(secretKey, entry.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("", "bookings@clinic.example")]
    [InlineData("   ", "bookings@clinic.example")]
    [InlineData("re_test_key", "")]
    [InlineData("re_test_key", "   ")]
    public async Task ResendEmailSender_SendAsync_MissingApiKeyOrFromAddress_ReturnsFailureWithZeroHttpCalls(
        string apiKey,
        string fromAddress)
    {
        var callCount = 0;
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            callCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var httpClient = new HttpClient(handler);
        var options = Options.Create(new ResendOptions
        {
            ApiKey = apiKey,
            FromAddress = fromAddress
        });

        var sut = new ResendEmailSender(httpClient, options, NullLogger<ResendEmailSender>.Instance);

        var result = await sut.SendAsync(
            new EmailMessage("patient@example.com", "Subject", "<p>Body</p>"),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
        Assert.Equal(0, callCount);
    }

    [Fact]
    public async Task ChannelNotificationQueue_EnqueuesInOrder_AndDropsWithWarningWhenBoundedCapacityExceeded()
    {
        var logger = new ListLogger<ChannelNotificationQueue>();
        var queue = new ChannelNotificationQueue(logger);

        var firstId = Guid.CreateVersion7();
        for (var i = 0; i < 4096; i++)
        {
            await queue.EnqueueAsync(i == 0 ? firstId : Guid.CreateVersion7());
        }

        Assert.Empty(logger.Entries);

        var overflowId = Guid.CreateVersion7();
        await queue.EnqueueAsync(overflowId);

        Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, logger.Entries[0].Level);

        using var cts = new CancellationTokenSource();
        var readIds = new List<Guid>(4096);
        await foreach (var id in queue.ReadAllAsync(cts.Token))
        {
            readIds.Add(id);
            if (readIds.Count == 4096)
            {
                cts.Cancel();
                break;
            }
        }

        Assert.Equal(4096, readIds.Count);
        Assert.Equal(firstId, readIds[0]);
        Assert.DoesNotContain(overflowId, readIds);
    }

    private sealed class FakeHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }
}
