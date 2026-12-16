using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using MawidFlow.Infrastructure.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using Xunit;

namespace MawidFlow.UnitTests.Infrastructure;

public sealed class SlowTransactionInterceptorTests
{
    [Fact]
    public void TransactionCommitted_WhenDurationExceeds2000Ms_LogsWarningAndCleansUp()
    {
        var timeProvider = new SteppingTimeProvider();
        var logger = new ListLogger<SlowTransactionInterceptor>();
        var interceptor = new SlowTransactionInterceptor(logger, timeProvider);
        using var connection = new DummyConnection();
        using var transaction = new DummyTransaction(connection);
        var eventData = CreateEndEventData(transaction);

        timeProvider.SetElapsedMs(0);
        interceptor.TransactionStarted(connection, eventData, transaction);

        timeProvider.SetElapsedMs(2500);
        interceptor.TransactionCommitted(transaction, eventData);

        Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, logger.Entries[0].Level);
        Assert.Contains("2500.0 ms", logger.Entries[0].Message, StringComparison.Ordinal);

        // Second completion without another start must be ignored (cleaned up).
        interceptor.TransactionCommitted(transaction, eventData);
        Assert.Single(logger.Entries);
    }

    [Fact]
    public async Task TransactionCommittedAsync_WhenDurationWithin2000Ms_DoesNotLogWarning()
    {
        var timeProvider = new SteppingTimeProvider();
        var logger = new ListLogger<SlowTransactionInterceptor>();
        var interceptor = new SlowTransactionInterceptor(logger, timeProvider);
        await using var connection = new DummyConnection();
        await using var transaction = new DummyTransaction(connection);
        var eventData = CreateEndEventData(transaction);

        timeProvider.SetElapsedMs(0);
        await interceptor.TransactionStartedAsync(connection, eventData, transaction);

        timeProvider.SetElapsedMs(2000);
        await interceptor.TransactionCommittedAsync(transaction, eventData);

        Assert.Empty(logger.Entries);
    }

    private static TransactionEndEventData CreateEndEventData(DbTransaction transaction)
    {
        var def = new EventDefinition(
            new StubLoggingOptions(),
            new EventId(1),
            LogLevel.Debug,
            "TestTransactionEvent",
            _ => (_, _) => { });

        return new TransactionEndEventData(
            def,
            (_, _) => string.Empty,
            transaction,
            context: null,
            Guid.NewGuid(),
            Guid.NewGuid(),
            async: false,
            DateTimeOffset.UtcNow,
            TimeSpan.Zero);
    }

    private sealed class SteppingTimeProvider : TimeProvider
    {
        private long _timestamp;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _timestamp;
        public void SetElapsedMs(long ms) => _timestamp = ms;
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

    private sealed class StubLoggingOptions : ILoggingOptions
    {
        public bool IsSensitiveDataLoggingEnabled => false;
        public bool IsSensitiveDataLoggingWarned { get; set; }
        public bool DetailedErrorsEnabled => false;
        public WarningsConfiguration WarningsConfiguration => new();
        public bool ShouldWarnForStringEnumValueInJson(Type enumType) => false;
        public void Initialize(IDbContextOptions options) { }
        public void Validate(IDbContextOptions options) { }
    }

    private sealed class DummyConnection : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get; set; } = string.Empty;
        public override string Database => string.Empty;
        public override string DataSource => string.Empty;
        public override string ServerVersion => string.Empty;
        public override ConnectionState State => ConnectionState.Open;
        public override void ChangeDatabase(string databaseName) { }
        public override void Close() { }
        public override void Open() { }
        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) => new DummyTransaction(this);
        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }

    private sealed class DummyTransaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.ReadCommitted;
        protected override DbConnection DbConnection => connection;
        public override void Commit() { }
        public override void Rollback() { }
    }
}
