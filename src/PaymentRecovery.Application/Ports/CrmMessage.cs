namespace PaymentRecovery.Application.Ports;

public sealed record CrmMessage(
    Guid OperationId,
    string OrderId,
    string PaymentId,
    string CustomerId,
    string Channel,
    string Text,
    Uri RetryUrl);
