namespace PaymentRecovery.Domain.Orders;

public sealed record CustomerOrder(
    string Id,
    string CustomerId,
    string PaymentId,
    string Product,
    decimal Amount,
    string Currency,
    bool IsPaid,
    bool CanContact,
    string Channel,
    Uri RetryUrl);
