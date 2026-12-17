namespace MawidFlow.Domain.ValueRules;

/// <summary>
/// Generates appointment booking reference codes in MWF-yyyy-nnnn format (FR-014).
/// </summary>
public interface IReferenceCodeGenerator
{
    string Generate(DateTime utcNow, TimeZoneInfo businessTimeZone);

    string GenerateForYear(int businessLocalYear);
}
