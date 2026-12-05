using System.Net.Http.Json;
using PaymentRecovery.Application.Ports;

namespace PaymentRecovery.Infrastructure.Connectors;

public sealed class HttpCrmConnector(HttpClient client) : ICrmConnector
{
    public async Task<string?> FindReceiptAsync(Guid operationId, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync("recovery/messages/" + operationId, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var receipt = await response.Content.ReadFromJsonAsync<CrmReceipt>(cancellationToken);
        return ValidateReceipt(receipt, operationId);
    }

    public async Task<string> QueueAsync(CrmMessage message, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "recovery/messages")
        {
            Content = JsonContent.Create(message)
        };
        request.Headers.Add("Idempotency-Key", message.OperationId.ToString());
        using var response = await client.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        var receipt = await response.Content.ReadFromJsonAsync<CrmReceipt>(cancellationToken);

        return ValidateReceipt(receipt, message.OperationId);
    }

    private static string ValidateReceipt(CrmReceipt? receipt, Guid operationId)
    {
        if (receipt is null || receipt.OperationId != operationId ||
            receipt.Status != "queued" || string.IsNullOrWhiteSpace(receipt.ReceiptId))
        {
            throw new InvalidDataException("CRM did not confirm the requested operation.");
        }

        return receipt.ReceiptId;
    }
}
