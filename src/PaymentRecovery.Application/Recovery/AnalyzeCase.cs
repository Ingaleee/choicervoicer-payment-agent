using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Application.Recovery;

public sealed class AnalyzeCase(
    IPaymentReader payments,
    IProductConnector product,
    IRecoveryReasoner reasoner,
    IRecoveryCaseStore cases,
    RecoveryPolicy policy,
    TimeProvider time)
{
    public async Task<RecoveryCase> RunAsync(Guid id, CancellationToken cancellationToken)
    {
        var current = await cases.GetAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recovery case does not exist.");

        if (current.State != CaseState.NeedsReview)
        {
            throw new RecoveryConflictException("Only a case awaiting analysis can be analyzed.");
        }

        var payment = await payments.GetAsync(current.Payment.Id, cancellationToken);
        var order = await product.FindOrderAsync(payment.Id, cancellationToken);
        var observed = current with { Payment = payment };
        var rejection = policy.Rejection(payment, order, time.GetUtcNow());
        RecoveryCase updated;

        if (rejection is not null)
        {
            updated = rejection == "already_paid"
                ? observed.Suppress(rejection, time.GetUtcNow()) with { Order = order }
                : observed.Review(rejection, time.GetUtcNow()) with { Order = order };
        }
        else
        {
            var decision = await reasoner.DecideAsync(payment, order!, cancellationToken);
            try
            {
                updated = observed.SetDecision(order!, decision, time.GetUtcNow());
            }
            catch (ArgumentException exception)
            {
                await cases.SaveAsync(
                    observed.Review("invalid_model_decision", time.GetUtcNow()),
                    current.Version,
                    cancellationToken);
                throw new InvalidDataException("The model returned an invalid recovery decision.", exception);
            }
        }

        await cases.SaveAsync(updated, current.Version, cancellationToken);
        return updated;
    }
}
