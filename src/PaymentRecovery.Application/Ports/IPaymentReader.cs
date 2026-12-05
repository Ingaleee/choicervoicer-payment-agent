using PaymentRecovery.Domain.Payments;

namespace PaymentRecovery.Application.Ports;

public interface IPaymentReader
{
    Task<IReadOnlyList<PaymentSnapshot>> ListAsync(DateTimeOffset since, CancellationToken cancellationToken);
    Task<PaymentSnapshot> GetAsync(string paymentId, CancellationToken cancellationToken);
}
