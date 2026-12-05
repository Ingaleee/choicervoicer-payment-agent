using PaymentRecovery.Domain.Orders;
using PaymentRecovery.Domain.Payments;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Application.Ports;

public interface IRecoveryReasoner
{
    Task<AgentDecision> DecideAsync(PaymentSnapshot payment, CustomerOrder order, CancellationToken cancellationToken);
}
