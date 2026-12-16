namespace MawidFlow.Application.Common.Ports;

public interface INotificationQueue
{
    ValueTask EnqueueAsync(Guid notificationLogId, CancellationToken ct = default);
}
