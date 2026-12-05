using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PaymentRecovery.Tests;

public sealed class RecoveryApiFactory(Uri upstream, string databasePath) : WebApplicationFactory<Program>
{
    public const string OperatorKey = "local-contract-check-key-32-characters";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Recovery:OperatorKey"] = OperatorKey,
                ["Recovery:DatabasePath"] = databasePath,
                ["Recovery:McpEndpoint"] = new Uri(upstream, "mcp").ToString(),
                ["Recovery:McpToken"] = "local-mcp-fixture-token",
                ["Recovery:ModelEndpoint"] = new Uri(upstream, "v1/").ToString(),
                ["Recovery:ModelKey"] = "local-model-fixture-token",
                ["Recovery:Model"] = "fixture-model",
                ["Recovery:ProductEndpoint"] = upstream.ToString(),
                ["Recovery:ProductToken"] = "local-product-fixture-token",
                ["Recovery:CrmEndpoint"] = upstream.ToString(),
                ["Recovery:CrmToken"] = "local-crm-fixture-token"
            });
        });
    }
}
