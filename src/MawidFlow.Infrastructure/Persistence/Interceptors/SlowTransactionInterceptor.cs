using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace MawidFlow.Infrastructure.Persistence.Interceptors;

public sealed class SlowTransactionInterceptor(
    ILogger<SlowTransactionInterceptor> logger,
    TimeProvider timeProvider) : DbTransactionInterceptor
{
    private const double ThresholdMs = 2000.0;

    // ConditionalWeakTable prevents retaining disposed uncommitted transactions/connections.
    private readonly ConditionalWeakTable<DbTransaction, StrongBox<long>> _starts = new();

    public override DbTransaction TransactionStarted(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result)
    {
        _starts.AddOrUpdate(result, new StrongBox<long>(timeProvider.GetTimestamp()));
        return base.TransactionStarted(connection, eventData, result);
    }

    public override ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection,
        TransactionEndEventData eventData,
        DbTransaction result,
        CancellationToken cancellationToken = default)
    {
        _starts.AddOrUpdate(result, new StrongBox<long>(timeProvider.GetTimestamp()));
        return base.TransactionStartedAsync(connection, eventData, result, cancellationToken);
    }

    public override void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        Complete(transaction, eventData.TransactionId, "Committed");
        base.TransactionCommitted(transaction, eventData);
    }

    public override Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Complete(transaction, eventData.TransactionId, "Committed");
        return base.TransactionCommittedAsync(transaction, eventData, cancellationToken);
    }

    public override void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
    {
        Complete(transaction, eventData.TransactionId, "RolledBack");
        base.TransactionRolledBack(transaction, eventData);
    }

    public override Task TransactionRolledBackAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Complete(transaction, eventData.TransactionId, "RolledBack");
        return base.TransactionRolledBackAsync(transaction, eventData, cancellationToken);
    }

    public override void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
    {
        Complete(transaction, eventData.TransactionId, "Failed");
        base.TransactionFailed(transaction, eventData);
    }

    public override Task TransactionFailedAsync(
        DbTransaction transaction,
        TransactionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Complete(transaction, eventData.TransactionId, "Failed");
        return base.TransactionFailedAsync(transaction, eventData, cancellationToken);
    }

    private void Complete(DbTransaction transaction, Guid transactionId, string outcome)
    {
        if (!_starts.TryGetValue(transaction, out var startStamp))
        {
            return;
        }

        _starts.Remove(transaction);
        var elapsedMs = timeProvider.GetElapsedTime(startStamp.Value).TotalMilliseconds;
        if (elapsedMs > ThresholdMs)
        {
            logger.LogWarning(
                "Slow database transaction {TransactionId} took {ElapsedMs:F1} ms ({Outcome}).",
                transactionId,
                elapsedMs,
                outcome);
        }
    }
}
