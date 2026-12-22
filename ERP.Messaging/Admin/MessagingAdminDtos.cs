namespace ERP.Messaging.Admin;

/// <summary>
/// A queue snapshot for the admin monitoring endpoint (Stage 30 Крок 7): depth
/// counters plus the consumer count, as reported by the RabbitMQ Management
/// API. <see cref="IsErrorQueue"/> flags the dead-letter (<c>_error</c>) queues
/// so a UI can separate them from the working queues.
/// </summary>
public sealed class QueueSnapshotDto
{
    public string Name { get; init; } = string.Empty;
    public bool IsErrorQueue { get; init; }
    /// <summary>Messages ready for delivery.</summary>
    public long Ready { get; init; }
    /// <summary>Messages delivered but not yet acknowledged.</summary>
    public long Unacked { get; init; }
    public long Total => Ready + Unacked;
    public int Consumers { get; init; }
}

/// <summary>
/// One message sitting in a dead-letter (<c>_error</c>) queue (Stage 30 Крок 7).
/// <see cref="MessageId"/> is the integration-event envelope id — the handle the
/// replay/discard endpoints act on — and <see cref="PayloadPreview"/> lets an
/// admin triage the failed event without leaving the UI.
/// </summary>
public sealed class DlqMessageDto
{
    public Guid? MessageId { get; init; }
    public string Queue { get; init; } = string.Empty;
    public string? ContentType { get; init; }
    /// <summary>Message type name: the AMQP <c>Type</c> property, or
    /// MassTransit's envelope <c>messageType</c> (urn: prefix stripped).</summary>
    public string? MessageType { get; init; }
    /// <summary>AMQP routing key the message arrived with.</summary>
    public string? RoutingKey { get; init; }
    /// <summary>Broker enqueue time (AMQP timestamp), when reported.</summary>
    public DateTime? EnqueuedAt { get; init; }
    /// <summary>Decoded payload, truncated for display.</summary>
    public string? PayloadPreview { get; init; }
}
