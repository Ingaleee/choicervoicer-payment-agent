using PaymentRecovery.Domain.Orders;

namespace PaymentRecovery.DemoBridge;

public sealed class DemoBridgeOptions
{
    public bool Enabled { get; init; }
    public string TestPaymentId { get; init; } = "";
    public decimal Amount { get; init; } = 1m;
    public string Currency { get; init; } = "RUB";
    public string ProductToken { get; init; } = "";
    public string CrmToken { get; init; } = "";
    public string DatabasePath { get; init; } = ".data/demo-receipts.db";

    public CustomerOrder Order => new(
        "demo-order", "demo-customer", TestPaymentId, "Личная игра - тестовый заказ",
        Amount, Currency, false, true, "email",
        new Uri("https://app.choicervoicer.ru/pricing?recovery_demo=1"));

    public void Validate()
    {
        if (!Enabled || string.IsNullOrWhiteSpace(TestPaymentId) ||
            TestPaymentId == "replace-with-issued-test-payment-id" || Amount <= 0 || Currency != "RUB" ||
            string.IsNullOrWhiteSpace(DatabasePath) ||
            ProductToken.Length < 32 || CrmToken.Length < 32 || ProductToken == CrmToken)
        {
            throw new InvalidOperationException(
                "Demo bridge requires explicit enablement, one test payment and separate service tokens.");
        }
    }
}
