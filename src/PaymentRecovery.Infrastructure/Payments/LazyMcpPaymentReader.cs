using ModelContextProtocol.Client;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Domain.Payments;
using PaymentRecovery.Infrastructure.Configuration;

namespace PaymentRecovery.Infrastructure.Payments;

public sealed class LazyMcpPaymentReader(RecoverySettings settings) : IPaymentReader, IAsyncDisposable
{
    private readonly SemaphoreSlim initialization = new(1, 1);
    private McpClient? client;
    private McpPaymentReader? reader;

    public async Task<IReadOnlyList<PaymentSnapshot>> ListAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        await (await ConnectAsync(cancellationToken)).ListAsync(since, cancellationToken);

    public async Task<PaymentSnapshot> GetAsync(string paymentId, CancellationToken cancellationToken) =>
        await (await ConnectAsync(cancellationToken)).GetAsync(paymentId, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (client is not null)
        {
            await client.DisposeAsync();
        }

        initialization.Dispose();
    }

    private async Task<McpPaymentReader> ConnectAsync(CancellationToken cancellationToken)
    {
        await initialization.WaitAsync(cancellationToken);
        try
        {
            if (reader is not null)
            {
                return reader;
            }

            var transport = new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = settings.McpEndpoint,
                TransportMode = HttpTransportMode.StreamableHttp,
                ConnectionTimeout = TimeSpan.FromSeconds(15),
                MaxReconnectionAttempts = 0,
                AdditionalHeaders = new Dictionary<string, string>
                {
                    ["Authorization"] = "Bearer " + settings.McpToken
                }
            });
            McpClient candidate;
            try
            {
                candidate = await McpClient.CreateAsync(transport, cancellationToken: cancellationToken);
            }
            catch
            {
                await transport.DisposeAsync();
                throw;
            }
            var candidateReader = new McpPaymentReader(candidate);
            try
            {
                await candidateReader.ValidateCapabilitiesAsync(cancellationToken);
            }
            catch
            {
                await candidate.DisposeAsync();
                throw;
            }

            client = candidate;
            reader = candidateReader;
            return reader;
        }
        finally
        {
            initialization.Release();
        }
    }
}
