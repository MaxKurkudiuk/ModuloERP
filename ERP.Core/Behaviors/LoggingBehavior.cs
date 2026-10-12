using System.Diagnostics;
using System.Text.Json;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Core.Behaviors;

/// <summary>
/// Audit trail for MediatR requests sent via <c>Send</c>: logs the request name,
/// its serialized payload and the handling time. Nothing in the system uses
/// <c>Send</c> yet (cross-module traffic goes through <c>Publish</c> — see
/// <see cref="AuditNotificationPublisher"/>), so this is forward cover for
/// future commands/queries. No manual _logger calls needed in services.
/// </summary>
public class LoggingBehavior<TRequest, TResponse>(ILogger<LoggingBehavior<TRequest, TResponse>> logger)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private readonly ILogger<LoggingBehavior<TRequest, TResponse>> _logger = logger;

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var name = typeof(TRequest).Name;
        _logger.LogInformation("[Audit] Handling {Request} {Payload}", name, JsonSerializer.Serialize(request));

        var sw = Stopwatch.StartNew();
        try
        {
            var response = await next();
            _logger.LogInformation("[Audit] Handled {Request} in {ElapsedMs}ms", name, sw.ElapsedMilliseconds);
            return response;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Audit] {Request} failed after {ElapsedMs}ms", name, sw.ElapsedMilliseconds);
            throw;
        }
    }
}
