using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Orders;
using Xunit;

namespace PaymentRecovery.DemoBridge.Tests;

public sealed class DemoBridgeHttpTests
{
    [Fact]
    public async Task HttpBoundariesRequireSeparateTokensAndExactlyTheAllowedPurchase()
    {
        var database = TemporaryDatabase();
        await using var app = new DemoBridgeFactory(database);
        using var client = app.CreateClient();
        var orderPath = "/api/v1/recovery/orders/by-payment/" + DemoBridgeFactory.PaymentId;

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(orderPath)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DemoBridgeFactory.CrmToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(orderPath)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DemoBridgeFactory.ProductToken);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync("/api/v1/recovery/orders/by-payment/another-payment")).StatusCode);

        using var response = await client.GetAsync(orderPath);
        response.EnsureSuccessStatusCode();
        Assert.True(response.Headers.CacheControl?.NoStore);
        var order = (await response.Content.ReadFromJsonAsync<CustomerOrder>())!;
        Assert.Equal(1m, order.Amount);
        Assert.Equal("RUB", order.Currency);
        Assert.Equal(DemoBridgeFactory.PaymentId, order.PaymentId);
        Assert.Equal("demo-customer", order.CustomerId);
        Assert.True(order.CanContact);
        Assert.False(order.IsPaid);

        var message = CreateMessage(order);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/v1/recovery/messages", message)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DemoBridgeFactory.CrmToken);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/recovery/messages", message)).StatusCode);
        client.DefaultRequestHeaders.Add("Idempotency-Key", message.OperationId.ToString("D"));
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/recovery/messages", message with { CustomerId = "other-customer" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/api/v1/recovery/messages", message with { RetryUrl = new Uri("https://foreign.invalid/") })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync("/api/v1/recovery/messages/" + Guid.NewGuid())).StatusCode);
        Assert.Equal(0, await ReceiptCount(database));
    }

    [Fact]
    public async Task AcceptedOperationSurvivesRestartAndRejectsChangedPayloadOrSecondOperation()
    {
        var database = TemporaryDatabase();
        CrmMessage message;
        DemoReceipt receipt;
        await using (var app = new DemoBridgeFactory(database))
        {
            using var client = app.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DemoBridgeFactory.ProductToken);
            var order = (await client.GetFromJsonAsync<CustomerOrder>(
                "/api/v1/recovery/orders/by-payment/" + DemoBridgeFactory.PaymentId))!;
            message = CreateMessage(order);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DemoBridgeFactory.CrmToken);
            client.DefaultRequestHeaders.Add("Idempotency-Key", message.OperationId.ToString("D"));
            using var accepted = await client.PostAsJsonAsync("/api/v1/recovery/messages", message);
            accepted.EnsureSuccessStatusCode();
            receipt = (await accepted.Content.ReadFromJsonAsync<DemoReceipt>())!;
            Assert.Equal("queued", receipt.Status);
            Assert.True(receipt.Demo);
            Assert.Equal(message.OperationId, receipt.OperationId);

            Assert.Equal(HttpStatusCode.Conflict,
                (await client.PostAsJsonAsync("/api/v1/recovery/messages", message with { Text = "Иной текст" })).StatusCode);
            var second = message with { OperationId = Guid.NewGuid() };
            client.DefaultRequestHeaders.Remove("Idempotency-Key");
            client.DefaultRequestHeaders.Add("Idempotency-Key", second.OperationId.ToString("D"));
            Assert.Equal(HttpStatusCode.Conflict,
                (await client.PostAsJsonAsync("/api/v1/recovery/messages", second)).StatusCode);
        }

        await using (var restarted = new DemoBridgeFactory(database))
        {
            using var client = restarted.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DemoBridgeFactory.CrmToken);
            Assert.Equal(receipt,
                await client.GetFromJsonAsync<DemoReceipt>("/api/v1/recovery/messages/" + message.OperationId));
            client.DefaultRequestHeaders.Add("Idempotency-Key", message.OperationId.ToString("D"));
            using var repeated = await client.PostAsJsonAsync("/api/v1/recovery/messages", message);
            repeated.EnsureSuccessStatusCode();
            Assert.Equal(receipt, await repeated.Content.ReadFromJsonAsync<DemoReceipt>());
        }

        Assert.Equal(1, await ReceiptCount(database));
    }

    [Fact]
    public async Task ConcurrentCopiesReturnOneDurableReceipt()
    {
        var database = TemporaryDatabase();
        await using var app = new DemoBridgeFactory(database);
        using var client = app.CreateClient();
        var order = new DemoBridgeOptions { TestPaymentId = DemoBridgeFactory.PaymentId }.Order;
        var message = CreateMessage(order);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", DemoBridgeFactory.CrmToken);
        client.DefaultRequestHeaders.Add("Idempotency-Key", message.OperationId.ToString("D"));

        var responses = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => client.PostAsJsonAsync("/api/v1/recovery/messages", message)));
        var receipts = new List<DemoReceipt>();
        foreach (var response in responses)
        {
            using (response)
            {
                response.EnsureSuccessStatusCode();
                receipts.Add((await response.Content.ReadFromJsonAsync<DemoReceipt>())!);
            }
        }

        Assert.Single(receipts.Distinct());
        Assert.Equal(1, await ReceiptCount(database));
    }

    private static CrmMessage CreateMessage(CustomerOrder order) => new(
        Guid.NewGuid(), order.Id, order.PaymentId, order.CustomerId, order.Channel,
        "Здравствуйте! Это тестовая проверка покупки.", order.RetryUrl);

    private static string TemporaryDatabase()
    {
        var directory = Path.Combine(Path.GetTempPath(), "payment-recovery-demo-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return Path.Combine(directory, "receipts.db");
    }

    private static async Task<int> ReceiptCount(string path)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM demo_receipts";
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
