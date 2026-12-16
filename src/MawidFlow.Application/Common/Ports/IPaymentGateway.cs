namespace MawidFlow.Application.Common.Ports;

// Out-of-scope payment gateway port; intentionally unimplemented in v1.
public interface IPaymentGateway
{
    Task<string> CreateCheckoutSessionAsync(Guid appointmentId, decimal amount, string currency, CancellationToken ct = default);
}
