namespace MawidFlow.Application.Identity;

/// <summary>
/// Canonical staff role names (FR-047).
/// </summary>
public static class StaffRoles
{
    public const string Admin = "Admin";
    public const string Receptionist = "Receptionist";
    public const string Provider = "Provider";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>(StringComparer.Ordinal) { Admin, Receptionist, Provider };
}
