using PaymentRecovery.Application.Ports;
using PaymentRecovery.DemoBridge;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(server => server.Limits.MaxRequestBodySize = 16 * 1024);
builder.Services.AddSingleton(provider =>
{
    var configured = provider.GetRequiredService<IConfiguration>().GetSection("RecoveryDemo").Get<DemoBridgeOptions>() ?? new();
    configured.Validate();
    return configured;
});
builder.Services.AddSingleton<DemoReceiptStore>();
builder.Services.AddProblemDetails();

var app = builder.Build();
var options = app.Services.GetRequiredService<DemoBridgeOptions>();
await app.Services.GetRequiredService<DemoReceiptStore>().InitializeAsync(app.Lifetime.ApplicationStopping);
app.UseExceptionHandler();
app.MapGet("/health", () => Results.Ok(new { status = "running", mode = "demo", externalDelivery = false }));

var orders = app.MapGroup("/api/v1/recovery/orders").AddEndpointFilter(new DemoTokenFilter(options.ProductToken));
orders.MapGet("/by-payment/{paymentId}", (string paymentId) =>
    paymentId == options.TestPaymentId ? Results.Ok(options.Order) : Results.NotFound());

var messages = app.MapGroup("/api/v1/recovery/messages").AddEndpointFilter(new DemoTokenFilter(options.CrmToken));
messages.MapGet("/{operationId:guid}", async (Guid operationId, DemoReceiptStore store, CancellationToken cancellationToken) =>
{
    var receipt = await store.FindAsync(operationId, cancellationToken);
    return receipt is null ? Results.NotFound() : Results.Ok(receipt);
});
messages.MapPost("/", async (CrmMessage message, HttpContext context, DemoReceiptStore store, CancellationToken cancellationToken) =>
{
    var key = context.Request.Headers["Idempotency-Key"];
    var order = options.Order;
    if (key.Count != 1 || !Guid.TryParse(key[0], out var operationId) ||
        operationId == Guid.Empty || operationId != message.OperationId ||
        message.OrderId != order.Id || message.PaymentId != order.PaymentId ||
        message.CustomerId != order.CustomerId || message.Channel != order.Channel ||
        message.RetryUrl != order.RetryUrl || string.IsNullOrWhiteSpace(message.Text) || message.Text.Length > 2000)
    {
        return Results.BadRequest(new { error = "invalid_demo_message" });
    }

    var receipt = await store.QueueAsync(message, cancellationToken);
    return receipt is null
        ? Results.Conflict(new { error = "demo_operation_or_order_already_used" })
        : Results.Ok(receipt);
});

app.Run();

public partial class Program;
