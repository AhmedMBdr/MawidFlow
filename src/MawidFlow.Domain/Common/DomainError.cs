namespace MawidFlow.Domain.Common;

public sealed record DomainError(string Code, string Title, int Status, string Detail);
