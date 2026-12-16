namespace MawidFlow.Application.Common.Ports;

public sealed record EmailMessage(string To, string Subject, string HtmlBody);

public sealed record EmailSendResult(bool Succeeded, string? ProviderMessageId = null, string? Error = null);

public interface IEmailSender
{
    Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken ct = default);
}
