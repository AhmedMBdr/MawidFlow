namespace MawidFlow.Application.Common.Options;

public sealed class MawidFlowOptions
{
    public const string SectionName = "MawidFlow";

    public int SlotStepMinutes { get; set; } = 15;
    public int PublicMinLeadMinutes { get; set; } = 60;
    public int PublicHorizonDays { get; set; } = 60;
    public int StaffHorizonDays { get; set; } = 365;
    public int WalkInBackdateMinutes { get; set; } = 15;
    public int NoShowGraceMinutes { get; set; } = 15;
    public int AlternativeSlotsMax { get; set; } = 5;
    public string PublicBaseUrl { get; set; } = string.Empty;

    public JwtOptions Jwt { get; set; } = new();
    public EmailOptions Email { get; set; } = new();
    public DemoOptions Demo { get; set; } = new();
    public ManageLookupOptions ManageLookup { get; set; } = new();
}

public sealed class JwtOptions
{
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 7;
}

public sealed class EmailOptions
{
    public int DailyCap { get; set; } = 95;
    public int MaxAttempts { get; set; } = 5;
}

public sealed class DemoOptions
{
    public bool Enabled { get; set; }
    public int ResetCooldownSeconds { get; set; } = 60;
}

public sealed class ManageLookupOptions
{
    public int MaxFailures { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 30;
}
