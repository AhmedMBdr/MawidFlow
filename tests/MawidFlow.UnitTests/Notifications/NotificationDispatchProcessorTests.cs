using MawidFlow.Application.Common.Options;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Notifications;
using MawidFlow.Domain.Entities;
using MawidFlow.Domain.Enums;
using MawidFlow.Infrastructure.Notifications;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace MawidFlow.UnitTests.Notifications;

public sealed class NotificationDispatchProcessorTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 17, 14, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task ProcessAsync_DuePendingEmail_MarksSentAndRecordsProviderMessageId()
    {
        var log = CreateEmailLog(nextAttemptAtUtc: FixedUtcNow);
        var store = new FakeDispatchStore(log);
        var sender = new FakeEmailSender((_, _) => Task.FromResult(new EmailSendResult(true, "re_ok_123")));
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var sut = CreateSut(store, sender, clock);

        await sut.ProcessAsync(log.Id, CancellationToken.None);

        Assert.Equal(1, sender.CallCount);
        Assert.Equal(1, store.SaveChangesCount);
        Assert.Equal(NotificationStatus.Sent, log.Status);
        Assert.Equal(FixedUtcNow, log.SentAtUtc);
        Assert.Equal("re_ok_123", log.ProviderMessageId);
        Assert.Equal((short)1, log.AttemptCount);
        Assert.Null(log.NextAttemptAtUtc);
        Assert.Null(log.LastError);
    }

    [Fact]
    public async Task ProcessAsync_FutureNextAttemptAtUtc_SkipsWithoutCallingSenderOrSaving()
    {
        var log = CreateEmailLog(nextAttemptAtUtc: FixedUtcNow.AddSeconds(1));
        var store = new FakeDispatchStore(log);
        var sender = new FakeEmailSender((_, _) => Task.FromResult(new EmailSendResult(true, "re_unused")));
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var sut = CreateSut(store, sender, clock);

        await sut.ProcessAsync(log.Id, CancellationToken.None);

        Assert.Equal(0, sender.CallCount);
        Assert.Equal(0, store.SaveChangesCount);
        Assert.Equal(NotificationStatus.Pending, log.Status);
        Assert.Equal((short)0, log.AttemptCount);
    }

    [Theory]
    [InlineData(NotificationChannel.WhatsAppLink, NotificationStatus.Generated)]
    [InlineData(NotificationChannel.Email, NotificationStatus.Sent)]
    [InlineData(NotificationChannel.Email, NotificationStatus.Failed)]
    [InlineData(NotificationChannel.Email, NotificationStatus.Suppressed)]
    public async Task ProcessAsync_NonPendingOrNonEmail_SkipsWithoutCallingSender(
        NotificationChannel channel,
        NotificationStatus status)
    {
        var log = CreateEmailLog();
        log.Channel = channel;
        log.Status = status;

        var store = new FakeDispatchStore(log);
        var sender = new FakeEmailSender((_, _) => Task.FromResult(new EmailSendResult(true, "re_unused")));
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var sut = CreateSut(store, sender, clock);

        await sut.ProcessAsync(log.Id, CancellationToken.None);

        Assert.Equal(0, sender.CallCount);
        Assert.Equal(0, store.SaveChangesCount);
        Assert.Equal(status, log.Status);
    }

    [Fact]
    public async Task ProcessAsync_DemoEnabled_NonAllowlisted_MarksSuppressedWithoutCheckingDailyCapOrCallingSender()
    {
        var log = CreateEmailLog(recipient: "blocked@example.com");
        var store = new FakeDispatchStore(log) { SentTodayCount = 95 };
        var sender = new FakeEmailSender((_, _) => Task.FromResult(new EmailSendResult(true, "re_unused")));
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var mawidOptions = new MawidFlowOptions { Demo = new DemoOptions { Enabled = true } };
        var resendOptions = new ResendOptions { DemoAllowlist = ["allowed@mawidflow.test"] };
        var sut = CreateSut(store, sender, clock, mawidOptions, resendOptions);

        await sut.ProcessAsync(log.Id, CancellationToken.None);

        Assert.Equal(0, sender.CallCount);
        Assert.Equal(0, store.CountSentCalls);
        Assert.Equal(1, store.SaveChangesCount);
        Assert.Equal(NotificationStatus.Suppressed, log.Status);
        Assert.Null(log.NextAttemptAtUtc);
        Assert.Equal((short)0, log.AttemptCount);
    }

    [Fact]
    public async Task ProcessAsync_DemoEnabled_AllowlistedCaseInsensitive_SendsNormally()
    {
        var log = CreateEmailLog(recipient: "Allowed@MawidFlow.Test");
        var store = new FakeDispatchStore(log) { SentTodayCount = 0 };
        var sender = new FakeEmailSender((_, _) => Task.FromResult(new EmailSendResult(true, "re_demo_ok")));
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var mawidOptions = new MawidFlowOptions { Demo = new DemoOptions { Enabled = true } };
        var resendOptions = new ResendOptions { DemoAllowlist = ["allowed@mawidflow.test"] };
        var sut = CreateSut(store, sender, clock, mawidOptions, resendOptions);

        await sut.ProcessAsync(log.Id, CancellationToken.None);

        Assert.Equal(1, sender.CallCount);
        Assert.Equal(1, store.CountSentCalls);
        Assert.Equal(NotificationStatus.Sent, log.Status);
        Assert.Equal("re_demo_ok", log.ProviderMessageId);
    }

    [Fact]
    public async Task ProcessAsync_WhenDailyCapReached_DefersToNextUtcMidnightWithoutIncrementingAttempts()
    {
        var log = CreateEmailLog(nextAttemptAtUtc: FixedUtcNow);
        var store = new FakeDispatchStore(log) { SentTodayCount = 95 };
        var sender = new FakeEmailSender((_, _) => Task.FromResult(new EmailSendResult(true, "re_unused")));
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var sut = CreateSut(store, sender, clock);

        await sut.ProcessAsync(log.Id, CancellationToken.None);

        var expectedUtcDayStart = new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc);
        var expectedNextMidnight = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

        Assert.Equal(0, sender.CallCount);
        Assert.Equal(1, store.SaveChangesCount);
        Assert.Equal(expectedUtcDayStart, store.LastUtcDayStart);
        Assert.Equal(expectedNextMidnight, store.LastNextUtcDayStart);
        Assert.Equal(NotificationStatus.Pending, log.Status);
        Assert.Equal((short)0, log.AttemptCount);
        Assert.Equal(expectedNextMidnight, log.NextAttemptAtUtc);
    }

    [Fact]
    public async Task ProcessAsync_BelowDailyCap_SendsEmail()
    {
        var log = CreateEmailLog();
        var store = new FakeDispatchStore(log) { SentTodayCount = 94 };
        var sender = new FakeEmailSender((_, _) => Task.FromResult(new EmailSendResult(true, "re_95th")));
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var sut = CreateSut(store, sender, clock);

        await sut.ProcessAsync(log.Id, CancellationToken.None);

        Assert.Equal(1, sender.CallCount);
        Assert.Equal(NotificationStatus.Sent, log.Status);
    }

    [Fact]
    public async Task ProcessAsync_FiveConsecutiveFailuresIncludingThrownException_AppliesBackoffThenMarksFailed()
    {
        const string secretKey = "re_secret_in_exception";
        var log = CreateEmailLog();
        var store = new FakeDispatchStore(log);
        var clock = new FakeTimeProvider(new DateTimeOffset(FixedUtcNow));
        var resendOptions = new ResendOptions { ApiKey = secretKey };

        var attemptInvocation = 0;
        var sender = new FakeEmailSender((_, _) =>
        {
            attemptInvocation++;
            if (attemptInvocation == 3)
            {
                throw new HttpRequestException($"Upstream boom {secretKey} " + new string('e', 1400));
            }

            return Task.FromResult(new EmailSendResult(false, Error: $"Failure #{attemptInvocation}"));
        });

        var sut = CreateSut(store, sender, clock, resendOptions: resendOptions);

        var expectedDelays = new[]
        {
            TimeSpan.FromMinutes(1),
            TimeSpan.FromMinutes(5),
            TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(2)
        };

        for (var i = 0; i < 4; i++)
        {
            var attemptStart = clock.GetUtcNow().UtcDateTime;
            await sut.ProcessAsync(log.Id, CancellationToken.None);

            Assert.Equal(NotificationStatus.Pending, log.Status);
            Assert.Equal((short)(i + 1), log.AttemptCount);
            Assert.Equal(attemptStart + expectedDelays[i], log.NextAttemptAtUtc);
            Assert.NotNull(log.LastError);
            Assert.InRange(log.LastError.Length, 1, 1000);
            Assert.DoesNotContain(secretKey, log.LastError, StringComparison.Ordinal);

            clock.Advance(expectedDelays[i]);
        }

        // 5th consecutive failure transitions to Failed with NextAttemptAtUtc = null
        await sut.ProcessAsync(log.Id, CancellationToken.None);

        Assert.Equal(5, sender.CallCount);
        Assert.Equal(5, store.SaveChangesCount);
        Assert.Equal(NotificationStatus.Failed, log.Status);
        Assert.Equal((short)5, log.AttemptCount);
        Assert.Null(log.NextAttemptAtUtc);
        Assert.NotNull(log.LastError);
        Assert.InRange(log.LastError.Length, 1, 1000);
    }

    [Fact]
    public async Task NotificationDispatcher_CreatesScopePerMessage_IsolatesUnhandledErrors_AndStopsOnCancellation()
    {
        var firstId = Guid.CreateVersion7();
        var secondId = Guid.CreateVersion7();
        var secondProcessed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var scopeIds = new List<Guid>();
        var queue = new ChannelNotificationQueue(NullLogger<ChannelNotificationQueue>.Instance);

        var services = new ServiceCollection();
        services.AddScoped<ScopedMarker>();
        services.AddScoped<INotificationDispatchProcessor>(sp =>
        {
            var marker = sp.GetRequiredService<ScopedMarker>();
            return new DelegateProcessor(id =>
            {
                scopeIds.Add(marker.ScopeId);
                if (id == firstId)
                {
                    throw new InvalidOperationException("Simulated transient database outage");
                }

                if (id == secondId)
                {
                    secondProcessed.TrySetResult();
                }

                return Task.CompletedTask;
            });
        });

        await using var provider = services.BuildServiceProvider();
        var logger = new ListLogger<NotificationDispatcher>();
        using var dispatcher = new NotificationDispatcher(
            queue,
            provider.GetRequiredService<IServiceScopeFactory>(),
            logger);

        using var cts = new CancellationTokenSource();
        await dispatcher.StartAsync(cts.Token);

        await queue.EnqueueAsync(firstId, CancellationToken.None);
        await queue.EnqueueAsync(secondId, CancellationToken.None);

        await secondProcessed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cts.CancelAsync();
        await dispatcher.StopAsync(CancellationToken.None);

        Assert.Equal(2, scopeIds.Count);
        Assert.NotEqual(scopeIds[0], scopeIds[1]);
        Assert.Contains(logger.Entries, e => e.Level == LogLevel.Error);
    }

    private static NotificationDispatchProcessor CreateSut(
        FakeDispatchStore store,
        FakeEmailSender sender,
        TimeProvider clock,
        MawidFlowOptions? mawidOptions = null,
        ResendOptions? resendOptions = null) =>
        new(
            store,
            sender,
            Options.Create(mawidOptions ?? new MawidFlowOptions()),
            Options.Create(resendOptions ?? new ResendOptions()),
            clock,
            NullLogger<NotificationDispatchProcessor>.Instance);

    private static NotificationLog CreateEmailLog(
        string recipient = "patient@example.com",
        DateTime? nextAttemptAtUtc = null) =>
        new()
        {
            Id = Guid.CreateVersion7(),
            AppointmentId = Guid.CreateVersion7(),
            CustomerId = Guid.CreateVersion7(),
            Channel = NotificationChannel.Email,
            TemplateKey = NotificationTemplateKey.BookingCreated,
            Locale = "en",
            Recipient = recipient,
            Subject = "Booking Received",
            Body = "<p>Details</p>",
            Status = NotificationStatus.Pending,
            AttemptCount = 0,
            NextAttemptAtUtc = nextAttemptAtUtc,
            CreatedAtUtc = FixedUtcNow.AddMinutes(-1)
        };

    private sealed class FakeDispatchStore(NotificationLog? log) : INotificationDispatchStore
    {
        public int SentTodayCount { get; set; }
        public int CountSentCalls { get; private set; }
        public int SaveChangesCount { get; private set; }
        public DateTime? LastUtcDayStart { get; private set; }
        public DateTime? LastNextUtcDayStart { get; private set; }

        public Task<NotificationLog?> GetByIdAsync(Guid id, CancellationToken ct = default) =>
            Task.FromResult(log is not null && log.Id == id ? log : null);

        public Task<int> CountSentEmailsForUtcDayAsync(DateTime utcDayStart, DateTime nextUtcDayStart, CancellationToken ct = default)
        {
            CountSentCalls++;
            LastUtcDayStart = utcDayStart;
            LastNextUtcDayStart = nextUtcDayStart;
            return Task.FromResult(SentTodayCount);
        }

        public Task SaveChangesAsync(CancellationToken ct = default)
        {
            SaveChangesCount++;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeEmailSender(Func<EmailMessage, CancellationToken, Task<EmailSendResult>> handler) : IEmailSender
    {
        public int CallCount { get; private set; }

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default)
        {
            CallCount++;
            return handler(message, ct);
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;
        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }

    private sealed class ScopedMarker
    {
        public Guid ScopeId { get; } = Guid.NewGuid();
    }

    private sealed class DelegateProcessor(Func<Guid, Task> onProcess) : INotificationDispatchProcessor
    {
        public Task ProcessAsync(Guid notificationLogId, CancellationToken ct = default) => onProcess(notificationLogId);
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
