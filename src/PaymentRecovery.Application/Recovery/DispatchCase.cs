using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Application.Recovery;

public sealed class DispatchCase(
    IRecoveryCaseStore cases,
    IPaymentReader payments,
    IProductConnector product,
    ICrmConnector crm,
    RecoveryPolicy policy,
    TimeProvider time)
{
    public async Task<RecoveryCase> RunAsync(Guid id, int expectedVersion, CancellationToken cancellationToken)
    {
        var current = await cases.GetAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recovery case does not exist.");

        if (current.State is CaseState.Queued or CaseState.Suppressed or CaseState.DeliveryUnknown)
        {
            return current;
        }

        if (current.Version != expectedVersion)
        {
            throw new RecoveryConflictException("The approved case changed.");
        }

        // Claim before rechecking or writing externally. Competing requests lose this CAS.
        var claimed = current.BeginDispatch(time.GetUtcNow());
        await cases.SaveAsync(claimed, expectedVersion, cancellationToken);
        RecoveryCase result;

        try
        {
            var payment = await payments.GetAsync(current.Payment.Id, cancellationToken);
            var order = await product.FindOrderAsync(payment.Id, cancellationToken);
            var rejection = policy.Rejection(payment, order, time.GetUtcNow());

            if (rejection is not null || order != current.Order)
            {
                result = claimed.Suppress(rejection ?? "order_changed_after_approval", time.GetUtcNow());
                await cases.SaveAsync(result, claimed.Version, CancellationToken.None);
                return result;
            }
        }
        catch (Exception)
        {
            await cases.SaveAsync(claimed.Review("recheck_failed", time.GetUtcNow()), claimed.Version, CancellationToken.None);
            throw;
        }

        try
        {
            var order = claimed.Order!;
            var receipt = await crm.QueueAsync(
                new CrmMessage(id, order.Id, order.PaymentId, order.CustomerId, order.Channel, claimed.Message!, order.RetryUrl),
                cancellationToken);
            result = claimed.Queue(receipt, time.GetUtcNow());
        }
        catch (Exception)
        {
            // The request may already be accepted by CRM. Its durable operation ID enables reconciliation.
            await cases.SaveAsync(claimed.DeliveryUnknown(time.GetUtcNow()), claimed.Version, CancellationToken.None);
            throw;
        }

        await cases.SaveAsync(result, claimed.Version, CancellationToken.None);
        return result;
    }
}
