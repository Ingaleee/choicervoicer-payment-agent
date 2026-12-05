namespace PaymentRecovery.Domain.Recovery;

public enum CaseState
{
    NeedsReview,
    AwaitingApproval,
    Approved,
    Dispatching,
    Queued,
    Suppressed,
    DeliveryUnknown
}
