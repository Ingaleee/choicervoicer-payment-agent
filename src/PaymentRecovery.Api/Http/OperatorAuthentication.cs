using System.Security.Cryptography;
using System.Text;
using PaymentRecovery.Infrastructure.Configuration;

namespace PaymentRecovery.Api.Http;

public sealed class OperatorAuthentication(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, RecoverySettings settings)
    {
        if (!context.Request.Path.StartsWithSegments("/api") &&
            !context.Request.Path.StartsWithSegments("/openapi"))
        {
            await next(context);
            return;
        }

        var supplied = context.Request.Headers.Authorization.ToString();
        var expected = "Bearer " + settings.OperatorKey;
        var actualHash = SHA256.HashData(Encoding.UTF8.GetBytes(supplied));
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected));
        if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        await next(context);
    }
}
