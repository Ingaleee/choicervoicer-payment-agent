using System.Text.Json.Serialization;
using PaymentRecovery.Api.Contracts;
using PaymentRecovery.Api.Http;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Application.Recovery;
using PaymentRecovery.Domain.Recovery;
using PaymentRecovery.Infrastructure.Configuration;
using PaymentRecovery.Infrastructure.Payments;
using PaymentRecovery.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true).AddEnvironmentVariables();
builder.Services.AddRecovery();
builder.Services.AddSingleton<IPaymentReader, LazyMcpPaymentReader>();
builder.Services.AddOpenApi(options => options.AddDocumentTransformer<OperatorSecurityDocument>());
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddRequestTimeouts(options => options.DefaultPolicy = new()
{
    Timeout = TimeSpan.FromSeconds(60)
});
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter<CaseState>(allowIntegerValues: false));
});

var app = builder.Build();
var settings = app.Services.GetRequiredService<RecoverySettings>();
var dataDirectory = Path.GetDirectoryName(Path.GetFullPath(settings.DatabasePath))!;
Directory.CreateDirectory(dataDirectory);
await app.Services.GetRequiredService<SqliteCaseStore>().InitializeAsync(app.Lifetime.ApplicationStopping);
app.UseExceptionHandler();
app.UseRequestTimeouts();
app.UseMiddleware<OperatorAuthentication>();
app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/health", () => Results.Ok(new { status = "running" }));
app.MapOpenApi();
var api = app.MapGroup("/api");
api.MapGet("/info", () => Results.Ok(new { demoMode = settings.DemoMode }));
api.MapGet("/cases", async (IRecoveryCaseStore cases, CancellationToken ct, int offset = 0, int limit = 50) =>
{
    if (offset < 0 || limit is < 1 or > 100)
    {
        return Results.BadRequest(new { error = "invalid_page" });
    }

    return Results.Ok(await cases.ListAsync(offset, limit, ct));
});
api.MapGet("/cases/{id:guid}", async (Guid id, IRecoveryCaseStore cases, CancellationToken ct) =>
{
    var recoveryCase = await cases.GetAsync(id, ct);
    return recoveryCase is null ? Results.NotFound() : Results.Ok(recoveryCase);
});
api.MapPost("/scan", async (ScanRequest request, ScanPayments scan, TimeProvider time, CancellationToken ct) =>
{
    var now = time.GetUtcNow();
    if (request.Since > now || request.Since < now.AddDays(-30))
    {
        return Results.BadRequest(new { error = "scan_window_must_be_within_30_days" });
    }

    return Results.Ok(new { created = await scan.RunAsync(request.Since, ct) });
});
api.MapPost("/cases/{id:guid}/analyze", (Guid id, AnalyzeCase analyze, CancellationToken ct) => analyze.RunAsync(id, ct));
api.MapPost("/cases/{id:guid}/approve", (Guid id, CaseRevision request, ApproveCase approve, CancellationToken ct) =>
    approve.RunAsync(id, request.Version, ct));
api.MapPost("/cases/{id:guid}/dispatch", (Guid id, CaseRevision request, DispatchCase dispatch, CancellationToken ct) =>
    dispatch.RunAsync(id, request.Version, ct));
api.MapPost("/cases/{id:guid}/reconcile", (Guid id, ReconcileCase reconcile, CancellationToken ct) =>
    reconcile.RunAsync(id, ct));

app.Run();

public partial class Program;
