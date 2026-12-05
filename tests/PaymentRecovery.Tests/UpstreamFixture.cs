using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Orders;
using PaymentRecovery.Domain.Payments;
using PaymentRecovery.Infrastructure.Connectors;

namespace PaymentRecovery.Tests;

public sealed class UpstreamFixture : IAsyncDisposable
{
    private readonly WebApplication app;
    public ConcurrentDictionary<string, PaymentSnapshot> Payments { get; } = new();
    public ConcurrentDictionary<string, CustomerOrder> Orders { get; } = new();
    public ConcurrentDictionary<Guid, CrmMessage> Messages { get; } = new();
    public ConcurrentBag<string> ToolCalls { get; } = [];
    public ConcurrentBag<string> ModelInputs { get; } = [];
    public bool LoseCrmResponse { get; set; }
    public bool RepeatCursor { get; set; }
    public bool UnsafeModelDraft { get; set; }
    public string ModelAction { get; set; } = "Contact";
    public Uri BaseUri { get; private set; } = null!;

    public UpstreamFixture()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        app = builder.Build();
        app.Use(async (context, next) =>
        {
            var token = context.Request.Path.Value switch
            {
                "/mcp" => "local-mcp-fixture-token",
                "/v1/chat/completions" => "local-model-fixture-token",
                var path when path!.StartsWith("/recovery/orders/", StringComparison.Ordinal) => "local-product-fixture-token",
                _ => "local-crm-fixture-token"
            };

            if (context.Request.Headers.Authorization != "Bearer " + token)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }

            await next(context);
        });
        app.MapPost("/mcp", HandleMcpAsync);
        app.MapDelete("/mcp", () => Results.Accepted());
        app.MapGet("/recovery/orders/by-payment/{id}", (string id) =>
            Orders.TryGetValue(id, out var order) ? Results.Ok(order) : Results.NotFound());
        app.MapPost("/recovery/messages", (CrmMessage message, HttpContext context) =>
        {
            if (context.Request.Headers["Idempotency-Key"] != message.OperationId.ToString())
            {
                return Results.BadRequest();
            }

            Messages.TryAdd(message.OperationId, message);
            return LoseCrmResponse
                ? Results.StatusCode(503)
                : Results.Ok(new CrmReceipt(message.OperationId, "receipt-" + message.OperationId, "queued"));
        });
        app.MapGet("/recovery/messages/{id:guid}", (Guid id) =>
            Messages.ContainsKey(id)
                ? Results.Ok(new CrmReceipt(id, "receipt-" + id, "queued"))
                : Results.NotFound());
        app.MapPost("/v1/chat/completions", HandleModelAsync);
    }

    public async Task StartAsync()
    {
        await app.StartAsync();
        BaseUri = new Uri(app.Urls.Single() + "/");
    }

    public void AddOrder(string id = "payment-1", string product = "Личные игры")
    {
        Payments[id] = new PaymentSnapshot(id, "canceled", 123.45m, "RUB", DateTimeOffset.UtcNow.AddHours(-2));
        Orders[id] = new CustomerOrder(
            "order-" + id, "customer-" + id, id, product, 123.45m, "RUB",
            false, true, "telegram", new Uri("https://app.choicervoicer.ru/pricing"));
    }

    public async ValueTask DisposeAsync() => await app.DisposeAsync();

    private async Task HandleMcpAsync(HttpContext context)
    {
        using var body = await JsonDocument.ParseAsync(context.Request.Body);
        var request = body.RootElement;
        if (!request.TryGetProperty("id", out var id))
        {
            context.Response.StatusCode = 202;
            return;
        }

        var method = request.GetProperty("method").GetString();
        object result;
        if (method == "initialize")
        {
            result = new
            {
                protocolVersion = request.GetProperty("params").GetProperty("protocolVersion").GetString(),
                capabilities = new { tools = new { listChanged = false } },
                serverInfo = new { name = "Local payment contract fixture", version = "1.0" }
            };
        }
        else if (method == "tools/list")
        {
            result = new
            {
                tools = new[] { "get_payment", "get_payments_list" }.Select(name => new
                {
                    name,
                    description = "Local contract fixture",
                    inputSchema = new { type = "object", properties = new { }, additionalProperties = true }
                })
            };
        }
        else if (method == "tools/call")
        {
            var parameters = request.GetProperty("params");
            var tool = parameters.GetProperty("name").GetString()!;
            ToolCalls.Add(tool);
            var arguments = parameters.GetProperty("arguments");
            object payload;
            if (tool == "get_payment")
            {
                payload = PaymentJson(Payments[arguments.GetProperty("id").GetString()!]);
            }
            else
            {
                var remaining = Payments.Values.OrderBy(payment => payment.Id).ToArray();
                var isNext = arguments.TryGetProperty("next_cursor", out _);
                payload = new
                {
                    items = (isNext ? remaining.Skip(1) : remaining.Take(1)).Select(PaymentJson).ToArray(),
                    next_cursor = RepeatCursor || (!isNext && remaining.Length > 1) ? "page-2" : null
                };
            }

            result = new
            {
                content = new[] { new { type = "text", text = JsonSerializer.Serialize(payload) } },
                isError = false
            };
        }
        else
        {
            throw new InvalidOperationException("Unsupported fixture method: " + method);
        }

        await context.Response.WriteAsJsonAsync(new { jsonrpc = "2.0", id = id.Clone(), result });
    }

    private async Task HandleModelAsync(HttpContext context)
    {
        using var reader = new StreamReader(context.Request.Body);
        ModelInputs.Add(await reader.ReadToEndAsync());
        var decision = new
        {
            action = ModelAction,
            reason = "Покупка осталась незавершённой, можно предложить помощь.",
            message = UnsafeModelDraft ? "<script>bad</script>" : "Здравствуйте! Хотите вернуться к покупке или нужна помощь?"
        };
        await context.Response.WriteAsJsonAsync(new
        {
            id = "chatcmpl-fixture",
            @object = "chat.completion",
            created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            model = "fixture-model",
            choices = new[]
            {
                new { index = 0, message = new { role = "assistant", content = JsonSerializer.Serialize(decision) }, finish_reason = "stop" }
            },
            usage = new { prompt_tokens = 20, completion_tokens = 30, total_tokens = 50 }
        });
    }

    private static object PaymentJson(PaymentSnapshot payment) => new
    {
        id = payment.Id,
        status = payment.Status,
        amount = new { value = payment.Amount.ToString("0.00", CultureInfo.InvariantCulture), currency = payment.Currency },
        created_at = payment.CreatedAt
    };
}
