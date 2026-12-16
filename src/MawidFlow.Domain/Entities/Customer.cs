namespace MawidFlow.Domain.Entities;

public class Customer
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string PhoneNormalized { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string PreferredLocale { get; set; } = "ar";
    public int NoShowCount { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
