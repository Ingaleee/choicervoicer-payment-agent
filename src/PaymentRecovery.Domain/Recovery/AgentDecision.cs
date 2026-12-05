namespace PaymentRecovery.Domain.Recovery;

public sealed record AgentDecision(DecisionAction Action, string Reason, string? Message);
