using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Application.Recovery;

public sealed class ScanPayments(IPaymentReader payments, IRecoveryCaseStore cases, AnalyzeCase analyze, TimeProvider time)
{
    public async Task<int> RunAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var candidates = await payments.ListAsync(since, cancellationToken);
        var created = 0;

        foreach (var payment in candidates)
        {
            if (created == 20)
            {
                break;
            }

            if (payment.Status == "succeeded" ||
                await cases.FindPaymentAsync(payment.Id, cancellationToken) is not null)
            {
                continue;
            }

            var recoveryCase = RecoveryCase.Create(payment, time.GetUtcNow());

            // Persist before external calls, so an interrupted analysis can be resumed by ID.
            if (!await cases.InsertAsync(recoveryCase, cancellationToken))
            {
                continue;
            }

            created++;
            await analyze.RunAsync(recoveryCase.Id, cancellationToken);
        }

        return created;
    }
}
