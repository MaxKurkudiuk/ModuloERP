using System.Diagnostics;
using System.Text.Json;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Core.Behaviors;

/// <summary>
/// Audit trail for MediatR notifications sent via <c>Publish</c>.
/// Pipeline behaviors (<see cref="LoggingBehavior{TRequest,TResponse}"/>) only run for
/// <c>Send</c>, never for notifications — so without this publisher, events like
/// <c>OrderCreatedEvent</c> would pass through MediatR completely unlogged.
/// Replicates the default foreach-await dispatch, adding audit lines around it.
/// <para>
/// Scope (Stage 30 Крок 6): this publisher only ever sees the MediatR half of
/// delivery. The broker half of contract dispatch is audited by the Bus/Dual
/// dispatchers in ERP.Messaging, which replicate this <c>[Audit]</c> format
/// with MessageId/CorrelationId/TraceId correlation.
/// </para>
/// </summary>
public class AuditNotificationPublisher(ILogger<AuditNotificationPublisher> logger) : INotificationPublisher
{
    private readonly ILogger<AuditNotificationPublisher> _logger = logger;

    public async Task Publish(
        IEnumerable<NotificationHandlerExecutor> handlerExecutors,
        INotification notification,
        CancellationToken cancellationToken)
    {
        var name = notification.GetType().Name;
        // NOTE: serialize with the runtime type — the static INotification type
        // would serialize as {} because System.Text.Json is not polymorphic by default.
        var payload = JsonSerializer.Serialize(notification, notification.GetType());

        _logger.LogInformation("[Audit] Publishing {Notification} {Payload}", name, payload);

        var sw = Stopwatch.StartNew();
        try
        {
            foreach (var executor in handlerExecutors)
            {
                await executor.HandlerCallback(notification, cancellationToken);
            }
            _logger.LogInformation("[Audit] Published {Notification} in {ElapsedMs}ms", name, sw.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Audit] {Notification} failed after {ElapsedMs}ms", name, sw.ElapsedMilliseconds);
            throw;
        }
    }
}
