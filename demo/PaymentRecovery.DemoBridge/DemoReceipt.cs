namespace PaymentRecovery.DemoBridge;

public sealed record DemoReceipt(Guid OperationId, string ReceiptId, string Status = "queued", bool Demo = true);
