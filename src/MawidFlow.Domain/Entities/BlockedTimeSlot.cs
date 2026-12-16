namespace MawidFlow.Domain.Entities;

public class BlockedTimeSlot
{
    public Guid Id { get; set; }
    public Guid? ProviderId { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
