using System.Net;
using System.Net.Http.Json;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Orders;

namespace PaymentRecovery.Infrastructure.Connectors;

public sealed class HttpProductConnector(HttpClient client) : IProductConnector
{
    public async Task<CustomerOrder?> FindOrderAsync(string paymentId, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(
            "recovery/orders/by-payment/" + Uri.EscapeDataString(paymentId),
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var order = await response.Content.ReadFromJsonAsync<CustomerOrder>(cancellationToken);
        if (order is null || string.IsNullOrWhiteSpace(order.Id) || string.IsNullOrWhiteSpace(order.CustomerId))
        {
            throw new InvalidDataException("The product returned an incomplete order.");
        }

        return order;
    }
}
