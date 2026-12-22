using System.Diagnostics;
using System.Text.Json;
using ERP.Contracts.Common;
using Microsoft.Extensions.Logging;

namespace ERP.Messaging.Dispatchers;

/// <summary>
/// Stage 30 Крок 6 audit line for the broker half of contract delivery
/// (plan item: AuditNotificationPublisher must also log broker messages
/// with MessageId/TraceId correlation). AuditNotificationPublisher only
/// ever sees MediatR notifications, so the bus path replicates its
/// <c>[Audit] Publishing …</c> format here instead; the MediatR half of
/// Dual-mode delivery keeps its own audit line from the publisher.
/// </summary>
internal static class BrokerAuditLog
{
    public static void LogPublish(ILogger logger, IntegrationEvent message)
    {
        var name = message.GetType().Name;
        // NOTE: serialize with the runtime type — the IntegrationEvent base
        // would serialize as {} because System.Text.Json is not polymorphic
        // (same note as AuditNotificationPublisher).
        var payload = JsonSerializer.Serialize(message, message.GetType());

        // TraceId comes from the ambient Activity when one exists (HTTP
        // requests); the processor-driven dispatch usually has none, hence
        // the em-dash fallback. MessageId/CorrelationId always ride the
        // contract envelope.
        logger.LogInformation(
            "[Audit] Publishing {Contract} to broker (MessageId={MessageId}, " +
            "CorrelationId={CorrelationId}, TraceId={TraceId}) {Payload}",
            name,
            message.MessageId,
            message.CorrelationId ?? "—",
            Activity.Current?.TraceId.ToString() ?? "—",
            payload);
    }
}
