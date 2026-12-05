using PaymentRecovery.Domain.Orders;

namespace PaymentRecovery.Application.Ports;

public interface IProductConnector
{
    Task<CustomerOrder?> FindOrderAsync(string paymentId, CancellationToken cancellationToken);
}
