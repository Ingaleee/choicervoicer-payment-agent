using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Application.Recovery;

public sealed class ApproveCase(IRecoveryCaseStore cases, TimeProvider time)
{
    public async Task<RecoveryCase> RunAsync(Guid id, int expectedVersion, CancellationToken cancellationToken)
    {
        var current = await cases.GetAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Recovery case does not exist.");

        if (current.Version != expectedVersion)
        {
            throw new RecoveryConflictException("The draft changed. Refresh it before approving.");
        }

        var approved = current.Approve(time.GetUtcNow());
        await cases.SaveAsync(approved, expectedVersion, cancellationToken);
        return approved;
    }
}
