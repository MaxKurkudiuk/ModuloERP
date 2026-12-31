using Yarp.ReverseProxy.Forwarder;

namespace ERP.Gateway.Middleware;

/// <summary>
/// Stage 32 Крок 1: translates infrastructure failures into Ukrainian
/// <c>ProblemDetails</c>. A forwarding error feature set by YARP (destination
/// unreachable, connection refused, timeout) becomes a 502; anything that
/// escapes the pipeline becomes a 500 — never a raw stack trace. Responses
/// that already started streaming are left to abort naturally.
/// </summary>
public sealed class GatewayErrorHandlingMiddleware(
    RequestDelegate next,
    ILogger<GatewayErrorHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected mid-request; no response to write or log.
            return;
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            logger.LogError(ex, "Unhandled exception in the gateway pipeline.");
            await GatewayProblemWriter.WriteAsync(
                context.Response,
                StatusCodes.Status500InternalServerError,
                "Внутрішня помилка сервера.",
                "Сталася непередбачена помилка. Спробуйте пізніше.");
            return;
        }

        if (context.Response.HasStarted || context.RequestAborted.IsCancellationRequested)
        {
            return;
        }

        var forwarderError = context.Features.Get<IForwarderErrorFeature>();
        if (forwarderError is null)
        {
            return;
        }

        logger.LogWarning(
            forwarderError.Exception,
            "Downstream request failed: {ForwarderError}.",
            forwarderError.Error);

        await GatewayProblemWriter.WriteAsync(
            context.Response,
            StatusCodes.Status502BadGateway,
            "Сервіс недоступний.",
            "Не вдалося з'єднатися із сервісом, що обслуговує запит. Спробуйте пізніше.");
    }
}
