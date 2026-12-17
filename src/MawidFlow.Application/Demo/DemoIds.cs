namespace MawidFlow.Application.Demo;

/// <summary>
/// Deterministic UUIDv7-formatted identifiers shared across demo profiles so issued JWTs survive resets.
/// </summary>
public static class DemoIds
{
    public static readonly Guid AdminUserId = new("01900001-0000-7000-8000-000000000001");
    public static readonly Guid ReceptionistUserId = new("01900001-0000-7000-8000-000000000002");
    public static readonly Guid DrSaraUserId = new("01900001-0000-7000-8000-000000000003");

    public static readonly Guid DrSaraProviderId = new("01900002-0000-7000-8000-000000000001");
    public static readonly Guid DrOmarProviderId = new("01900002-0000-7000-8000-000000000002");
    public static readonly Guid DrLaylaProviderId = new("01900002-0000-7000-8000-000000000003");

    public static readonly Guid ClinicBlockId = CreateDeterministic(6, 1);

    public static readonly IReadOnlyList<Guid> AllPersonaUserIds =
    [
        AdminUserId,
        ReceptionistUserId,
        DrSaraUserId
    ];

    public static readonly IReadOnlyList<Guid> ServiceIds = CreateRange(3, 6);
    public static readonly IReadOnlyList<Guid> CustomerIds = CreateRange(4, 25);
    public static readonly IReadOnlyList<Guid> WorkingHourIds = CreateRange(5, 36);
    public static readonly IReadOnlyList<Guid> AppointmentIds = CreateRange(7, 60);
    public static readonly IReadOnlyList<Guid> NotificationIds = CreateRange(8, 20);

    public static Guid GetPersonaUserId(DemoPersona persona) => persona switch
    {
        DemoPersona.Admin => AdminUserId,
        DemoPersona.Receptionist => ReceptionistUserId,
        DemoPersona.DrSara => DrSaraUserId,
        _ => throw new ArgumentOutOfRangeException(nameof(persona), persona, "Unsupported demo persona.")
    };

    public static Guid CreateDeterministic(uint group, int index) =>
        new($"0190000{group:x}-0000-7000-8000-{index:d12}");

    private static Guid[] CreateRange(uint group, int count) =>
        Enumerable.Range(1, count).Select(i => CreateDeterministic(group, i)).ToArray();
}
