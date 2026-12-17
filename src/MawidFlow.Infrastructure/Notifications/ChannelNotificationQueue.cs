using System.Threading.Channels;
using MawidFlow.Application.Common.Ports;
using MawidFlow.Application.Notifications;
using Microsoft.Extensions.Logging;

namespace MawidFlow.Infrastructure.Notifications;

public sealed class ChannelNotificationQueue(
    ILogger<ChannelNotificationQueue> logger) : INotificationQueue, INotificationQueueReader
{
    public const int Capacity = 4096;

    private readonly Channel<Guid> _channel = Channel.CreateBounded<Guid>(
        new BoundedChannelOptions(Capacity)
        {
            // Wait mode makes non-blocking TryWrite return false when full so we drop the write and log a warning.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

    public ValueTask EnqueueAsync(Guid notificationLogId, CancellationToken ct = default)
    {
        if (!_channel.Writer.TryWrite(notificationLogId))
        {
            logger.LogWarning(
                "Notification queue reached capacity ({Capacity}); dropped notification {NotificationLogId} for hourly sweep recovery.",
                Capacity,
                notificationLogId);
        }

        return ValueTask.CompletedTask;
    }

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct = default) =>
        _channel.Reader.ReadAllAsync(ct);
}
