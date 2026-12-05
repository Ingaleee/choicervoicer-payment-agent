using PaymentRecovery.Domain.Orders;
using PaymentRecovery.Domain.Payments;

namespace PaymentRecovery.Domain.Recovery;

public sealed record RecoveryCase(
    Guid Id,
    PaymentSnapshot Payment,
    CustomerOrder? Order,
    CaseState State,
    string Reason,
    string? Message,
    int Version,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? ReceiptId = null)
{
    public static RecoveryCase Create(PaymentSnapshot payment, DateTimeOffset now) =>
        new(Guid.NewGuid(), payment, null, CaseState.NeedsReview, "awaiting_analysis", null, 0, now, now);

    public RecoveryCase SetDecision(CustomerOrder order, AgentDecision decision, DateTimeOffset now)
    {
        RequireState(CaseState.NeedsReview);

        if (!Enum.IsDefined(decision.Action) ||
            string.IsNullOrWhiteSpace(decision.Reason) || decision.Reason.Length > 1000)
        {
            throw new ArgumentException("The model must provide a bounded decision and explanation.");
        }

        if (decision.Action == DecisionAction.Contact &&
            (string.IsNullOrWhiteSpace(decision.Message) || decision.Message.Length > 1000 ||
             decision.Message.Contains("://", StringComparison.Ordinal) ||
             decision.Message.Contains('<') || decision.Message.Contains('>')))
        {
            throw new ArgumentException("The draft must contain plain text without generated links.");
        }

        return this with
        {
            Order = order,
            State = decision.Action == DecisionAction.Contact ? CaseState.AwaitingApproval : CaseState.NeedsReview,
            Reason = decision.Reason,
            Message = decision.Action == DecisionAction.Contact ? decision.Message : null,
            Version = Version + 1,
            UpdatedAt = now
        };
    }

    public RecoveryCase Approve(DateTimeOffset now)
    {
        RequireState(CaseState.AwaitingApproval);
        return Advance(CaseState.Approved, Reason, now);
    }

    public RecoveryCase BeginDispatch(DateTimeOffset now)
    {
        RequireState(CaseState.Approved);
        return Advance(CaseState.Dispatching, Reason, now);
    }

    public RecoveryCase Queue(string receiptId, DateTimeOffset now)
    {
        if (State is not (CaseState.Dispatching or CaseState.DeliveryUnknown))
        {
            throw new RecoveryConflictException("Only an attempted dispatch can receive a CRM receipt.");
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(receiptId);
        return Advance(CaseState.Queued, "crm_accepted", now) with { ReceiptId = receiptId };
    }

    public RecoveryCase Suppress(string reason, DateTimeOffset now) =>
        Advance(CaseState.Suppressed, reason, now);

    public RecoveryCase Review(string reason, DateTimeOffset now) =>
        Advance(CaseState.NeedsReview, reason, now);

    public RecoveryCase DeliveryUnknown(DateTimeOffset now)
    {
        RequireState(CaseState.Dispatching);
        return Advance(CaseState.DeliveryUnknown, "crm_outcome_unknown", now);
    }

    private RecoveryCase Advance(CaseState state, string reason, DateTimeOffset now) =>
        this with { State = state, Reason = reason, Version = Version + 1, UpdatedAt = now };

    private void RequireState(CaseState expected)
    {
        if (State != expected)
        {
            throw new RecoveryConflictException($"Expected {expected}, received {State}.");
        }
    }
}
