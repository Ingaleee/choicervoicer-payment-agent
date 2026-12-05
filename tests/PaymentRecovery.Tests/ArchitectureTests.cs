using PaymentRecovery.Application.Recovery;
using PaymentRecovery.Domain.Recovery;
using Xunit;

namespace PaymentRecovery.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void Business_layers_do_not_depend_on_storage_http_or_model_implementations()
    {
        var domain = typeof(RecoveryCase).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        var application = typeof(ScanPayments).Assembly.GetReferencedAssemblies().Select(assembly => assembly.Name).ToArray();
        var forbidden = new[] { "PaymentRecovery.Infrastructure", "PaymentRecovery.Api", "ModelContextProtocol", "Microsoft.Data.Sqlite", "OpenAI" };

        Assert.DoesNotContain("PaymentRecovery.Application", domain);
        foreach (var reference in forbidden)
        {
            Assert.DoesNotContain(reference, domain);
            Assert.DoesNotContain(reference, application);
        }
    }
}
