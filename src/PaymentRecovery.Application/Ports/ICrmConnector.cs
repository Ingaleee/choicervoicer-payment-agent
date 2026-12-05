namespace PaymentRecovery.Application.Ports;

public interface ICrmConnector
{
    Task<string> QueueAsync(CrmMessage message, CancellationToken cancellationToken);
    Task<string?> FindReceiptAsync(Guid operationId, CancellationToken cancellationToken);
}
