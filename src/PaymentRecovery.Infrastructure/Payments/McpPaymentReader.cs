using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Payments;

namespace PaymentRecovery.Infrastructure.Payments;

public sealed class McpPaymentReader(McpClient client) : IPaymentReader
{
    public async Task ValidateCapabilitiesAsync(CancellationToken cancellationToken)
    {
        var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
        var names = tools.Select(tool => tool.Name).ToHashSet(StringComparer.Ordinal);

        if (!names.Contains("get_payment") || !names.Contains("get_payments"))
        {
            throw new InvalidOperationException("The connected shop must expose get_payment and get_payments.");
        }
    }

    public async Task<IReadOnlyList<PaymentSnapshot>> ListAsync(DateTimeOffset since, CancellationToken cancellationToken)
    {
        var payments = new Dictionary<string, PaymentSnapshot>(StringComparer.Ordinal);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;

        do
        {
            var arguments = new Dictionary<string, object?>
            {
                ["created_at_gte"] = since.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                ["limit"] = 100
            };

            if (cursor is not null)
            {
                arguments["cursor"] = cursor;
            }

            var response = await CallAsync("get_payments", arguments, cancellationToken);
            foreach (var item in response.GetProperty("items").EnumerateArray())
            {
                var payment = Parse(item);
                payments[payment.Id] = payment;
            }

            cursor = response.TryGetProperty("next_cursor", out var next) ? next.GetString() : null;
            if (cursor is not null && (!cursors.Add(cursor) || cursors.Count > 100))
            {
                throw new InvalidDataException("The payment provider returned invalid pagination.");
            }
        }
        while (!string.IsNullOrEmpty(cursor));

        return payments.Values.ToArray();
    }

    public async Task<PaymentSnapshot> GetAsync(string paymentId, CancellationToken cancellationToken)
    {
        var response = await CallAsync(
            "get_payment",
            new Dictionary<string, object?> { ["id"] = paymentId },
            cancellationToken);
        var payment = Parse(response);

        if (payment.Id != paymentId)
        {
            throw new InvalidDataException("The provider returned a different payment.");
        }

        return payment;
    }

    private async Task<JsonElement> CallAsync(string name, Dictionary<string, object?> arguments, CancellationToken cancellationToken)
    {
        var result = await client.CallToolAsync(name, arguments, cancellationToken: cancellationToken);
        if (result.IsError == true)
        {
            throw new InvalidDataException("The payment tool rejected the request.");
        }

        if (result.StructuredContent is { } structured)
        {
            return structured.Clone();
        }

        var blocks = result.Content.OfType<TextContentBlock>().ToArray();
        if (blocks.Length != 1)
        {
            throw new InvalidDataException("Expected one structured payment response.");
        }

        using var document = JsonDocument.Parse(blocks[0].Text);
        return document.RootElement.Clone();
    }

    private static PaymentSnapshot Parse(JsonElement item)
    {
        var amount = item.GetProperty("amount");
        var value = decimal.Parse(amount.GetProperty("value").GetString()!, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        var id = item.GetProperty("id").GetString();
        var currency = amount.GetProperty("currency").GetString();
        var status = item.GetProperty("status").GetString();

        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(currency) ||
            string.IsNullOrWhiteSpace(status) || value <= 0)
        {
            throw new InvalidDataException("The provider returned incomplete payment data.");
        }

        return new PaymentSnapshot(id, status, value, currency, item.GetProperty("created_at").GetDateTimeOffset());
    }
}
