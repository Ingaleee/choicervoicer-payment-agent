using PaymentRecovery.Domain.Orders;
using PaymentRecovery.Domain.Payments;
using PaymentRecovery.Domain.Recovery;
using Xunit;

namespace PaymentRecovery.Tests;

public sealed class PolicyTests
{
    private readonly DateTimeOffset now = DateTimeOffset.UtcNow;
    private readonly RecoveryPolicy policy = new(TimeSpan.FromMinutes(30), "app.choicervoicer.ru");

    [Theory]
    [InlineData("succeeded", "already_paid")]
    [InlineData("waiting_for_capture", "payment_status_ineligible")]
    [InlineData("new_provider_status", "payment_status_ineligible")]
    public void Paid_and_unrecognized_states_are_ineligible(string status, string reason)
    {
        var payment = Payment() with { Status = status };
        Assert.Equal(reason, policy.Rejection(payment, Order(), now));
    }

    [Fact]
    public void Matching_uses_exact_amount_identity_and_contact_permission()
    {
        var payment = Payment();
        var order = Order();
        Assert.Null(policy.Rejection(payment, order, now));
        Assert.Equal("payment_order_mismatch", policy.Rejection(payment, order with { Amount = 100.011m }, now));
        Assert.Equal("payment_order_mismatch", policy.Rejection(payment, order with { PaymentId = "different" }, now));
        Assert.Equal("payment_order_mismatch", policy.Rejection(payment, order with { Currency = "USD" }, now));
        Assert.Equal("contact_unavailable", policy.Rejection(payment, order with { CanContact = false }, now));
        Assert.Equal("invalid_retry_destination", policy.Rejection(payment, order with { RetryUrl = new Uri("https://evil.example") }, now));
        Assert.Equal("payment_too_recent", policy.Rejection(payment with { CreatedAt = now.AddMinutes(-1) }, order, now));
    }

    [Fact]
    public void Decision_cannot_skip_approval_or_inject_a_generated_link()
    {
        var current = RecoveryCase.Create(Payment(), now);
        Assert.Throws<RecoveryConflictException>(() => current.BeginDispatch(now));
        Assert.Throws<ArgumentException>(() => current.SetDecision(
            Order(), new AgentDecision(DecisionAction.Contact, "Reason", "Go to https://evil.example"), now));
        var draft = current.SetDecision(Order(), new AgentDecision(DecisionAction.Contact, "Reason", "Помочь с покупкой?"), now);
        Assert.Equal(CaseState.AwaitingApproval, draft.State);
        Assert.Throws<RecoveryConflictException>(() => draft.BeginDispatch(now));
    }

    private PaymentSnapshot Payment() => new("payment", "canceled", 100.01m, "RUB", now.AddHours(-1));
    private static CustomerOrder Order() => new(
        "order", "customer", "payment", "Игры", 100.01m, "RUB", false, true, "email",
        new Uri("https://app.choicervoicer.ru/pricing"));
}
