namespace MawidFlow.Application.Common.Ports;

public interface ICurrentUser
{
    Guid? UserId { get; }
    Guid? ProviderId { get; }
    string? Role { get; }
    bool IsAuthenticated { get; }
}
