using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Application.Recovery;

public sealed class ReconcileCase(IRecoveryCaseStore cases, ICrmConnector crm, TimeProvider time)
{
    public async Task<RecoveryCase> RunAsync(Guid id, CancellationToken cancellationToken)
    {
        var current = await cases.GetAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recovery case does not exist.");

        if (current.State is not (CaseState.Dispatching or CaseState.DeliveryUnknown))
        {
            throw new RecoveryConflictException("Only an unconfirmed dispatch can be reconciled.");
        }

        var receipt = await crm.FindReceiptAsync(id, cancellationToken);
        if (receipt is null)
        {
            return current;
        }

        var queued = current.Queue(receipt, time.GetUtcNow());
        await cases.SaveAsync(queued, current.Version, cancellationToken);
        return queued;
    }
}
