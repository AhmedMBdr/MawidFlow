using MawidFlow.Application.Demo;

namespace MawidFlow.Infrastructure.Demo;

public sealed class DemoResetState : IDemoResetState
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _lastResetTicks;

    public DateTime? LastResetAtUtc
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastResetTicks);
            return ticks == 0 ? null : new DateTime(ticks, DateTimeKind.Utc);
        }
    }

    public async Task<IDisposable> AcquireLockAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        return new Releaser(_gate);
    }

    public void RecordReset(DateTime resetAtUtc)
    {
        var utcTicks = resetAtUtc.Kind == DateTimeKind.Utc
            ? resetAtUtc.Ticks
            : resetAtUtc.ToUniversalTime().Ticks;
        Interlocked.Exchange(ref _lastResetTicks, utcTicks);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                gate.Release();
            }
        }
    }
}
