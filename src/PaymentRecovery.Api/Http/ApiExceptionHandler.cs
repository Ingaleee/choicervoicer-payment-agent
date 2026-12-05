using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using PaymentRecovery.Domain.Recovery;

namespace PaymentRecovery.Api.Http;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var status = exception switch
        {
            RecoveryConflictException => StatusCodes.Status409Conflict,
            KeyNotFoundException => StatusCodes.Status404NotFound,
            ArgumentException => StatusCodes.Status400BadRequest,
            _ => StatusCodes.Status502BadGateway
        };
        var code = status switch
        {
            409 => "case_conflict",
            404 => "case_not_found",
            400 => "invalid_request",
            _ => "dependency_failed"
        };

        // Log the exception type and trace once, without provider bodies, credentials or customer data.
        logger.LogWarning("Recovery request failed with {Code}, type {Type}, trace {Trace}",
            code, exception.GetType().Name, context.TraceIdentifier);
        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(
            new ProblemDetails { Status = status, Title = code, Extensions = { ["traceId"] = context.TraceIdentifier } },
            cancellationToken);
        return true;
    }
}
