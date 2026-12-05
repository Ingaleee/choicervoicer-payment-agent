namespace PaymentRecovery.Domain.Recovery;

public sealed class RecoveryConflictException(string message) : Exception(message);
