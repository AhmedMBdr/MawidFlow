using MawidFlow.Domain.Enums;

namespace MawidFlow.Domain.Entities;

public class NotificationLog
{
    public Guid Id { get; set; }
    public Guid AppointmentId { get; set; }
    public Guid CustomerId { get; set; }
    public NotificationChannel Channel { get; set; }
    public NotificationTemplateKey TemplateKey { get; set; }
    public string Locale { get; set; } = string.Empty;
    public string Recipient { get; set; } = string.Empty;
    public string? Subject { get; set; }
    public string Body { get; set; } = string.Empty;
    public NotificationStatus Status { get; set; }
    public short AttemptCount { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }
    public string? LastError { get; set; }
    public string? ProviderMessageId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? SentAtUtc { get; set; }
}
