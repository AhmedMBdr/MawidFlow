namespace MawidFlow.Domain.Common;

public class DomainException(DomainError error) : Exception(error.Detail)
{
    public DomainError Error { get; } = error;
}
