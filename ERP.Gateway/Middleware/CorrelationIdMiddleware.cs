using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ERP.Gateway.Middleware;

/// <summary>
/// Stage 32 Крок 1: <c>X-Correlation-Id</c> at the gateway edge. Mirrors the
/// ERP.API middleware (Stage 31 Крок 6): accept the client header only when it
/// matches the conservative allowlist, otherwise generate a fresh GUID; echo
/// it on the response, park it in <see cref="HttpContext.Items"/> (read by the
/// YARP request transform) and the logging scope, and stamp it on the current
/// activity.
/// </summary>
public partial class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    public const string ItemKey = "CorrelationId";

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,128}$")]
    private static partial Regex AllowedPattern();

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = context.Request.Headers[HeaderName].FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(correlationId) || !AllowedPattern().IsMatch(correlationId))
        {
            correlationId = Guid.NewGuid().ToString();
        }

        context.Items[ItemKey] = correlationId;
        // Replace any malformed/incoming value with the sanitized one so the
        // default YARP header copy can never forward a rejected value.
        context.Request.Headers[HeaderName] = correlationId;
        // Echo before the response starts so error responses (401/403/429/502)
        // still carry the id.
        context.Response.Headers[HeaderName] = correlationId;

        var activity = Activity.Current;
        if (activity is not null)
        {
            activity.SetTag("correlation.id", correlationId);
            activity.AddBaggage("correlation.id", correlationId);
        }

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await next(context);
        }
    }
}
