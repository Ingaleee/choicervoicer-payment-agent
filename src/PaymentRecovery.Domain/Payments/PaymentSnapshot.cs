namespace PaymentRecovery.Domain.Payments;

public sealed record PaymentSnapshot(
    string Id,
    string Status,
    decimal Amount,
    string Currency,
    DateTimeOffset CreatedAt);
