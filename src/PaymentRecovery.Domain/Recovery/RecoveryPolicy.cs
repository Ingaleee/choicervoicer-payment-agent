using PaymentRecovery.Domain.Orders;
using PaymentRecovery.Domain.Payments;

namespace PaymentRecovery.Domain.Recovery;

public sealed class RecoveryPolicy(TimeSpan minimumAge, string retryHost)
{
    public string? Rejection(PaymentSnapshot payment, CustomerOrder? order, DateTimeOffset now)
    {
        if (order is null)
        {
            return "order_not_found";
        }

        if (payment.Id != order.PaymentId || payment.Amount != order.Amount ||
            payment.Currency != order.Currency || payment.Amount <= 0)
        {
            return "payment_order_mismatch";
        }

        if (payment.Status == "succeeded" || order.IsPaid)
        {
            return "already_paid";
        }

        if (payment.Status is not ("pending" or "canceled"))
        {
            return "payment_status_ineligible";
        }

        if (payment.CreatedAt > now || now - payment.CreatedAt < minimumAge)
        {
            return "payment_too_recent";
        }

        if (!order.CanContact || order.Channel is not ("email" or "telegram"))
        {
            return "contact_unavailable";
        }

        if (!order.RetryUrl.IsAbsoluteUri || order.RetryUrl.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(order.RetryUrl.Host, retryHost, StringComparison.OrdinalIgnoreCase) ||
            !string.IsNullOrEmpty(order.RetryUrl.UserInfo))
        {
            return "invalid_retry_destination";
        }

        return null;
    }
}
