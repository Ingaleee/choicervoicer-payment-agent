using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using PaymentRecovery.Application.Ports;
using Xunit;

namespace PaymentRecovery.Tests;

public sealed class RecoveryFlowTests : IAsyncLifetime
{
    private readonly UpstreamFixture upstream = new();
    private readonly string database = Path.Combine(Path.GetTempPath(), "payment-recovery-" + Guid.NewGuid() + ".db");
    private RecoveryApiFactory factory = null!;
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        await upstream.StartAsync();
        factory = new RecoveryApiFactory(upstream.BaseUri, database);
        client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", RecoveryApiFactory.OperatorKey);
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await factory.DisposeAsync();
        await upstream.DisposeAsync();
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            File.Delete(database + suffix);
        }
    }

    [Fact]
    public async Task Full_path_uses_mcp_model_and_sqlite_then_queues_once_in_crm()
    {
        upstream.AddOrder(product: "Личные игры");
        upstream.AddOrder("payment-2", "Другой продукт");
        var scan = await ScanAsync();
        scan.EnsureSuccessStatusCode();
        Assert.Equal(2, (await scan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());

        var cases = await CasesAsync();
        Assert.Equal(2, cases.Length);
        Assert.All(cases, row => Assert.Equal("AwaitingApproval", row.GetProperty("state").GetString()));
        Assert.Equal(2, upstream.ToolCalls.Count(tool => tool == "get_payments"));
        Assert.Contains("get_payment", upstream.ToolCalls);
        Assert.Equal(2, upstream.ModelInputs.Count);
        Assert.All(upstream.ModelInputs, body => Assert.DoesNotContain("customer-payment", body));
        Assert.All(upstream.ModelInputs, body =>
        {
            using var request = JsonDocument.Parse(body);
            Assert.Equal("none", request.RootElement.GetProperty("reasoning_effort").GetString());
            var hasLimit = request.RootElement.TryGetProperty("max_completion_tokens", out var limit) ||
                request.RootElement.TryGetProperty("max_tokens", out limit);
            Assert.True(hasLimit);
            Assert.Equal(1200, limit.GetInt32());
        });

        var row = cases.Single(item => item.GetProperty("payment").GetProperty("id").GetString() == "payment-1");
        var id = row.GetProperty("id").GetGuid();
        var version = row.GetProperty("version").GetInt32();
        var approved = await PostRevisionAsync(id, "approve", version);
        approved.EnsureSuccessStatusCode();
        var approvedCase = await approved.Content.ReadFromJsonAsync<JsonElement>();
        var approvedVersion = approvedCase.GetProperty("version").GetInt32();

        var queued = await PostRevisionAsync(id, "dispatch", approvedVersion);
        queued.EnsureSuccessStatusCode();
        var repeated = await PostRevisionAsync(id, "dispatch", approvedVersion);
        repeated.EnsureSuccessStatusCode();
        var message = Assert.Single(upstream.Messages).Value;
        Assert.Equal(id, message.OperationId);
        Assert.Equal("order-payment-1", message.OrderId);
        Assert.Equal("payment-1", message.PaymentId);
        Assert.Equal("customer-payment-1", message.CustomerId);
        Assert.Equal("telegram", message.Channel);
        Assert.Equal("Здравствуйте! Хотите вернуться к покупке или нужна помощь?", message.Text);
        Assert.Equal(new Uri("https://app.choicervoicer.ru/pricing"), message.RetryUrl);

        await ScanAsync();
        Assert.Equal(2, (await CasesAsync()).Length);
        Assert.Equal(2, upstream.ModelInputs.Count);

        await using var connection = new SqliteConnection("Data Source=" + database);
        await connection.OpenAsync();
        await using var audit = connection.CreateCommand();
        audit.CommandText = "SELECT count(*) FROM recovery_events WHERE case_id=$id";
        audit.Parameters.AddWithValue("$id", id.ToString());
        Assert.Equal(5L, await audit.ExecuteScalarAsync());
    }

    [Fact]
    public async Task Payment_completed_after_approval_is_suppressed_before_crm()
    {
        var row = await DraftAsync();
        var id = row.GetProperty("id").GetGuid();
        var approved = await PostRevisionAsync(id, "approve", row.GetProperty("version").GetInt32());
        var version = (await approved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
        upstream.Payments["payment-1"] = upstream.Payments["payment-1"] with { Status = "succeeded" };

        var response = await PostRevisionAsync(id, "dispatch", version);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Suppressed", result.GetProperty("state").GetString());
        Assert.Equal("already_paid", result.GetProperty("reason").GetString());
        Assert.Empty(upstream.Messages);
    }

    [Fact]
    public async Task Payment_list_uses_UTC_milliseconds_for_a_non_UTC_filter()
    {
        var reader = factory.Services.GetRequiredService<IPaymentReader>();
        var since = new DateTimeOffset(2026, 12, 5, 12, 34, 56, TimeSpan.FromHours(3)).AddTicks(1234567);

        var payments = await reader.ListAsync(since, CancellationToken.None);

        Assert.Empty(payments);
        Assert.Equal("2026-12-05T09:34:56.123Z", Assert.Single(upstream.PaymentListFilters));
    }

    [Fact]
    public async Task Lost_crm_response_is_reconciled_without_repeating_the_write()
    {
        var row = await DraftAsync();
        var id = row.GetProperty("id").GetGuid();
        var approved = await PostRevisionAsync(id, "approve", row.GetProperty("version").GetInt32());
        var version = (await approved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
        upstream.LoseCrmResponse = true;

        var response = await PostRevisionAsync(id, "dispatch", version);
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var current = await client.GetFromJsonAsync<JsonElement>("/api/cases/" + id);
        Assert.Equal("DeliveryUnknown", current.GetProperty("state").GetString());
        await PostRevisionAsync(id, "dispatch", version);
        Assert.Single(upstream.Messages);

        var reconciled = await client.PostAsync("/api/cases/" + id + "/reconcile", null);
        reconciled.EnsureSuccessStatusCode();
        Assert.Equal("Queued", (await reconciled.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        Assert.Single(upstream.Messages);
    }

    [Fact]
    public async Task Concurrent_dispatches_have_one_winner_and_stale_approval_is_rejected()
    {
        var row = await DraftAsync();
        var id = row.GetProperty("id").GetGuid();
        var version = row.GetProperty("version").GetInt32();
        var approved = await PostRevisionAsync(id, "approve", version);
        var stale = await PostRevisionAsync(id, "approve", version);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var approvedVersion = (await approved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();

        var responses = await Task.WhenAll(
            PostRevisionAsync(id, "dispatch", approvedVersion),
            PostRevisionAsync(id, "dispatch", approvedVersion));
        Assert.Contains(responses, response => response.IsSuccessStatusCode);
        Assert.All(responses, response => Assert.Contains(response.StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.Single(upstream.Messages);
    }

    [Fact]
    public async Task Changed_customer_or_contact_permission_invalidates_approval()
    {
        var row = await DraftAsync();
        var id = row.GetProperty("id").GetGuid();
        var approved = await PostRevisionAsync(id, "approve", row.GetProperty("version").GetInt32());
        upstream.Orders["payment-1"] = upstream.Orders["payment-1"] with { CanContact = false };

        var version = (await approved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetInt32();
        var result = await PostRevisionAsync(id, "dispatch", version);
        result.EnsureSuccessStatusCode();
        Assert.Equal("contact_unavailable", (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("reason").GetString());
        Assert.Empty(upstream.Messages);
    }

    [Fact]
    public async Task Untrusted_model_draft_and_invalid_cursor_never_queue_messages()
    {
        upstream.AddOrder();
        upstream.UnsafeModelDraft = true;
        var response = await ScanAsync();
        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(upstream.Messages);
        Assert.Equal("NeedsReview", (await CasesAsync())[0].GetProperty("state").GetString());

        upstream.RepeatCursor = true;
        response = await ScanAsync();
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Empty(upstream.Messages);
    }

    [Fact]
    public async Task Http_contract_is_protected_and_published()
    {
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/cases")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/info")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anonymous.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/cases?limit=101")).StatusCode);
        var information = await client.GetFromJsonAsync<JsonElement>("/api/info");
        Assert.False(information.GetProperty("demoMode").GetBoolean());
        Assert.Single(information.EnumerateObject());

        var schema = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var paths = schema.GetProperty("paths");
        Assert.Equal("bearer", schema.GetProperty("components").GetProperty("securitySchemes").GetProperty("Operator").GetProperty("scheme").GetString());
        Assert.True(paths.GetProperty("/api/cases").GetProperty("get").TryGetProperty("security", out _));
        foreach (var path in new[] { "/api/scan", "/api/cases", "/api/cases/{id}/approve", "/api/cases/{id}/reconcile" })
        {
            Assert.True(paths.TryGetProperty(path, out _), path);
        }
    }

    [Theory]
    [InlineData("Wait")]
    [InlineData("Review")]
    public async Task Model_can_decline_contact_and_operator_cannot_approve_it(string action)
    {
        upstream.ModelAction = action;
        var row = await DraftAsync();
        var id = row.GetProperty("id").GetGuid();

        Assert.Equal("NeedsReview", row.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, row.GetProperty("message").ValueKind);
        var approval = await PostRevisionAsync(id, "approve", row.GetProperty("version").GetInt32());

        Assert.Equal(HttpStatusCode.Conflict, approval.StatusCode);
        Assert.Empty(upstream.Messages);
    }

    [Theory]
    [InlineData(429)]
    [InlineData(502)]
    [InlineData(504)]
    public async Task Model_gateway_failure_is_not_retried_and_case_can_be_resumed(int status)
    {
        upstream.AddOrder();
        using var scan = await client.PostAsJsonAsync("/api/scan", new { since = DateTimeOffset.UtcNow.AddDays(-1) });
        scan.EnsureSuccessStatusCode();
        var saved = Assert.Single(await CasesAsync());
        var casePath = "/api/cases/" + saved.GetProperty("id").GetGuid();
        upstream.ModelStatus = status;

        using var failed = await client.PostAsJsonAsync(casePath + "/analyze", new { });

        Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
        Assert.Single(upstream.ModelInputs);
        Assert.Empty(upstream.Messages);
        var afterFailure = Assert.Single(await CasesAsync());
        Assert.Equal(saved.GetProperty("id").GetGuid(), afterFailure.GetProperty("id").GetGuid());
        Assert.Equal("NeedsReview", afterFailure.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, afterFailure.GetProperty("message").ValueKind);

        upstream.ModelStatus = 200;
        using var resumed = await client.PostAsJsonAsync(casePath + "/analyze", new { });
        resumed.EnsureSuccessStatusCode();
        Assert.Equal("AwaitingApproval", (await resumed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        Assert.Equal(2, upstream.ModelInputs.Count);
        Assert.Empty(upstream.Messages);
    }

    [Fact]
    public async Task Discovery_saves_the_batch_without_waiting_for_a_model_and_analysis_resumes_by_id()
    {
        for (var index = 0; index < 20; index++)
        {
            upstream.AddOrder("batch-" + index);
        }

        using var scan = await client.PostAsJsonAsync("/api/scan", new { since = DateTimeOffset.UtcNow.AddDays(-1) });
        scan.EnsureSuccessStatusCode();
        Assert.Equal(20, (await scan.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());
        Assert.Empty(upstream.ModelInputs);
        var cases = await CasesAsync();
        Assert.Equal(20, cases.Length);
        Assert.All(cases, row => Assert.Equal("awaiting_analysis", row.GetProperty("reason").GetString()));

        using var analyzed = await client.PostAsJsonAsync("/api/cases/" + cases[0].GetProperty("id").GetGuid() + "/analyze", new { });
        analyzed.EnsureSuccessStatusCode();
        Assert.Equal("AwaitingApproval", (await analyzed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        Assert.Single(upstream.ModelInputs);
        Assert.Empty(upstream.Messages);
    }

    private async Task<HttpResponseMessage> ScanAsync()
    {
        var scan = await client.PostAsJsonAsync("/api/scan", new { since = DateTimeOffset.UtcNow.AddDays(-1) });
        if (!scan.IsSuccessStatusCode)
        {
            return scan;
        }

        foreach (var row in await CasesAsync())
        {
            if (row.GetProperty("reason").GetString() != "awaiting_analysis")
            {
                continue;
            }

            var analyzed = await client.PostAsJsonAsync("/api/cases/" + row.GetProperty("id").GetGuid() + "/analyze", new { });
            if (!analyzed.IsSuccessStatusCode)
            {
                scan.Dispose();
                return analyzed;
            }

            analyzed.Dispose();
        }

        return scan;
    }

    private async Task<JsonElement[]> CasesAsync() =>
        await client.GetFromJsonAsync<JsonElement[]>("/api/cases") ?? [];

    private async Task<JsonElement> DraftAsync()
    {
        upstream.AddOrder();
        (await ScanAsync()).EnsureSuccessStatusCode();
        return (await CasesAsync()).Single();
    }

    private Task<HttpResponseMessage> PostRevisionAsync(Guid id, string action, int version) =>
        client.PostAsJsonAsync($"/api/cases/{id}/{action}", new { version });
}
