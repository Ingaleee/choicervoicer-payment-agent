using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Application.Ports;

public interface IRecoveryCaseStore
{
    Task<RecoveryCase?> FindPaymentAsync(string paymentId, CancellationToken cancellationToken);
    Task<RecoveryCase?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<RecoveryCase>> ListAsync(int offset, int limit, CancellationToken cancellationToken);
    Task<bool> InsertAsync(RecoveryCase recoveryCase, CancellationToken cancellationToken);
    Task SaveAsync(RecoveryCase recoveryCase, int expectedVersion, CancellationToken cancellationToken);
}
