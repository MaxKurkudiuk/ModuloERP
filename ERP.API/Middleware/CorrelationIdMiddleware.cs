using System.Text.RegularExpressions;
using ERP.Core.Messaging;

namespace ERP.API.Middleware;

/// <summary>
/// Stage 31 Крок 6: <c>X-Correlation-Id</c> propagation. The gateway/client
/// may supply the header; otherwise (or when it is malformed) a fresh id is
/// generated. The id is echoed on the response, pushed into the logging
/// scope, and parked in <see cref="CorrelationContext"/> so EventPublisher
/// stamps it onto integration-event envelopes.
/// <para>
/// Security: only a conservative charset (alphanumerics, dot, underscore,
/// hyphen, ≤128) is accepted — CR/LF cannot reach here (Kestrel rejects
/// them), but control/formatting characters (RTL override, zero-width)
/// must not enter logs, echoed headers, or the journal payload either;
/// anything else falls back to a fresh GUID.
/// </para>
/// </summary>
public class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    private const string AllowedPattern = @"^[A-Za-z0-9._-]{1,128}$";

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[HeaderName].FirstOrDefault()?.Trim();
        if (correlationId is null || !Regex.IsMatch(correlationId, AllowedPattern))
            correlationId = Guid.NewGuid().ToString();

        // Echo before the response starts so clients/gateways can correlate.
        context.Response.Headers[HeaderName] = correlationId;

        CorrelationContext.CurrentCorrelationId = correlationId;

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}
