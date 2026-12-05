using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace PaymentRecovery.Api.Http;

public sealed class OperatorSecurityDocument : IOpenApiDocumentTransformer
{
    public Task TransformAsync(OpenApiDocument document, OpenApiDocumentTransformerContext context, CancellationToken cancellationToken)
    {
        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["Operator"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            Description = "Private operator credential. Supply it in the Authorization header."
        };

        foreach (var path in document.Paths.Where(entry => entry.Key.StartsWith("/api/", StringComparison.Ordinal)))
        {
            foreach (var operation in path.Value.Operations!.Values)
            {
                operation.Security =
                [
                    new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference("Operator", document)] = []
                    }
                ];
            }
        }

        return Task.CompletedTask;
    }
}
