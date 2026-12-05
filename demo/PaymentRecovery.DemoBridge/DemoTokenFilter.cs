using System.Security.Cryptography;
using System.Text;

namespace PaymentRecovery.DemoBridge;

public sealed class DemoTokenFilter(string expectedToken) : IEndpointFilter
{
    private readonly byte[] expected = Encoding.UTF8.GetBytes(expectedToken);

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var values = context.HttpContext.Request.Headers.Authorization;
        var authorization = values.Count == 1 ? values[0] : null;
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            !CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(authorization[7..])))
        {
            return ValueTask.FromResult<object?>(Results.Unauthorized());
        }

        context.HttpContext.Response.Headers.CacheControl = "no-store";
        return next(context);
    }
}
