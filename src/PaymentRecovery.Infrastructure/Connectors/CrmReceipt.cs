namespace PaymentRecovery.Infrastructure.Connectors;

public sealed record CrmReceipt(Guid OperationId, string ReceiptId, string Status);
