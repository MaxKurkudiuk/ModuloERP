using System.Text.RegularExpressions;
using ERP.Core.Messaging;

namespace ERP.Services.Inventory.Middleware;

/// <summary>
/// Stage 32 Крок 2: <c>X-Correlation-Id</c> propagation for the extracted
/// Inventory service. The gateway forwards its correlation header; a missing
/// or malformed id falls back to a fresh GUID. The id is echoed on the
/// response, pushed into the logging scope and parked in
/// <see cref="CorrelationContext"/> so the local event publisher stamps it
/// onto integration-event envelopes (same contract as ERP.API).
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

        context.Response.Headers[HeaderName] = correlationId;
        CorrelationContext.CurrentCorrelationId = correlationId;

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}