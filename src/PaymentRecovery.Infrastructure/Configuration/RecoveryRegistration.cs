using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net.Http.Headers;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenAI;
using PaymentRecovery.Application.Ports;
using PaymentRecovery.Application.Recovery;
using PaymentRecovery.Domain.Recovery;
using PaymentRecovery.Infrastructure.Connectors;
using PaymentRecovery.Infrastructure.Persistence;
using PaymentRecovery.Infrastructure.Reasoning;

namespace PaymentRecovery.Infrastructure.Configuration;

public static class RecoveryRegistration
{
    public static IServiceCollection AddRecovery(this IServiceCollection services)
    {
        services.AddOptions<RecoverySettings>().BindConfiguration("Recovery");
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<IOptions<RecoverySettings>>().Value;
            settings.Validate();
            return settings;
        });
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<RecoverySettings>();
            return new RecoveryPolicy(TimeSpan.FromMinutes(settings.MinimumAgeMinutes), settings.RetryHost);
        });
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<RecoverySettings>();
            return new SqliteCaseStore(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {
                    DataSource = Path.GetFullPath(settings.DatabasePath),
                    DefaultTimeout = 10
                }.ToString());
        });
        services.AddSingleton<IRecoveryCaseStore>(provider => provider.GetRequiredService<SqliteCaseStore>());
        services.AddSingleton<IChatClient>(provider =>
        {
            var settings = provider.GetRequiredService<RecoverySettings>();
            return new OpenAIClient(
                new ApiKeyCredential(settings.ModelKey),
                new OpenAIClientOptions
                {
                    Endpoint = settings.ModelEndpoint!,
                    RetryPolicy = new ClientRetryPolicy(0)
                })
                .GetChatClient(settings.Model)
                .AsIChatClient();
        });
        services.AddSingleton<IRecoveryReasoner, ModelRecoveryReasoner>();
        services.AddHttpClient<IProductConnector, HttpProductConnector>((provider, client) =>
        {
            var settings = provider.GetRequiredService<RecoverySettings>();
            client.BaseAddress = settings.ProductEndpoint;
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.ProductToken);
        });
        services.AddHttpClient<ICrmConnector, HttpCrmConnector>((provider, client) =>
        {
            var settings = provider.GetRequiredService<RecoverySettings>();
            client.BaseAddress = settings.CrmEndpoint;
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.CrmToken);
        });

        services.AddScoped<AnalyzeCase>();
        services.AddScoped<ScanPayments>();
        services.AddScoped<ApproveCase>();
        services.AddScoped<DispatchCase>();
        services.AddScoped<ReconcileCase>();
        return services;
    }
}
