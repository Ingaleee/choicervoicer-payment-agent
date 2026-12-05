namespace PaymentRecovery.Infrastructure.Configuration;

public sealed class RecoverySettings
{
    public string OperatorKey { get; init; } = "";
    public bool DemoMode { get; init; }
    public string DatabasePath { get; init; } = ".data/recovery.db";
    public Uri McpEndpoint { get; init; } = new("https://mcp.yookassa.ru/hackathon");
    public string McpToken { get; init; } = "";
    public Uri? ModelEndpoint { get; init; }
    public string ModelKey { get; init; } = "";
    public string Model { get; init; } = "";
    public Uri? ProductEndpoint { get; init; }
    public string ProductToken { get; init; } = "";
    public Uri? CrmEndpoint { get; init; }
    public string CrmToken { get; init; } = "";
    public string RetryHost { get; init; } = "app.choicervoicer.ru";
    public int MinimumAgeMinutes { get; init; } = 30;

    public void Validate()
    {
        if (OperatorKey.Length < 32 || string.IsNullOrWhiteSpace(McpToken) ||
            string.IsNullOrWhiteSpace(ModelKey) || string.IsNullOrWhiteSpace(Model) ||
            string.IsNullOrWhiteSpace(ProductToken) || string.IsNullOrWhiteSpace(CrmToken) ||
            string.IsNullOrWhiteSpace(RetryHost) || MinimumAgeMinutes is < 1 or > 1440)
        {
            throw new InvalidOperationException("Configure the operator key, MCP, model and connector settings.");
        }

        foreach (var endpoint in new[] { McpEndpoint, ModelEndpoint, ProductEndpoint, CrmEndpoint })
        {
            if (endpoint is null || !endpoint.IsAbsoluteUri ||
                (endpoint.Scheme != Uri.UriSchemeHttps && !(endpoint.Scheme == Uri.UriSchemeHttp && endpoint.IsLoopback)) ||
                !string.IsNullOrEmpty(endpoint.UserInfo))
            {
                throw new InvalidOperationException("Endpoints require HTTPS. HTTP is allowed only on loopback for local checks.");
            }
        }
    }
}
