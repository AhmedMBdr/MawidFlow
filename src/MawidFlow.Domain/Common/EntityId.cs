namespace MawidFlow.Domain.Common;

public static class EntityId
{
    public static Guid New() => Guid.CreateVersion7();
}
