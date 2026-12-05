using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace PaymentRecovery.DemoBridge.Tests;

internal sealed class DemoBridgeFactory(string databasePath) : WebApplicationFactory<Program>
{
    internal const string ProductToken = "local-demo-product-token-32-characters";
    internal const string CrmToken = "local-demo-crm-token-32-characters-long";
    internal const string PaymentId = "local-demo-test-payment";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RecoveryDemo:Enabled"] = "true",
                ["RecoveryDemo:TestPaymentId"] = PaymentId,
                ["RecoveryDemo:ProductToken"] = ProductToken,
                ["RecoveryDemo:CrmToken"] = CrmToken,
                ["RecoveryDemo:DatabasePath"] = databasePath
            });
        });
    }
}
