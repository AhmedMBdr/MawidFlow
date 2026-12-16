namespace MawidFlow.Domain.Entities;

public class Provider
{
    public Guid Id { get; set; }
    public Guid? UserId { get; set; }
    public string NameAr { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string? SpecialtyAr { get; set; }
    public string? SpecialtyEn { get; set; }
    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
