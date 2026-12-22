namespace ERP.Messaging.Admin;

/// <summary>
/// Read-only queue monitoring plus dead-letter recovery for the admin
/// endpoints (Stage 30 Крок 7). Queue/DLQ reads go through the RabbitMQ
/// Management HTTP API (non-destructive); replay/discard consume from the
/// <c>_error</c> queue over AMQP, since RabbitMQ offers no random access by
/// message id. Implementations surface broker connectivity as
/// <see cref="MessagingUnavailableException"/>, which the controller maps to
/// a 503 with a Ukrainian message.
/// </summary>
public interface IMessagingAdminService
{
    /// <summary>Every queue in the configured vhost with depth + consumer counts.</summary>
    Task<IReadOnlyList<QueueSnapshotDto>> GetQueuesAsync(CancellationToken cancellationToken);

    /// <summary>Messages currently sitting in one dead-letter queue.</summary>
    Task<IReadOnlyList<DlqMessageDto>> GetDlqMessagesAsync(string queue, CancellationToken cancellationToken);

    /// <summary>
    /// Re-publishes the message with <paramref name="messageId"/> to its
    /// original consumer queue. Returns <c>false</c> when no error queue holds
    /// it (the controller turns that into a 404).
    /// </summary>
    Task<bool> ReplayAsync(Guid messageId, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the message with <paramref name="messageId"/> from the dead-letter
    /// queue. Returns <c>false</c> when no error queue holds it.
    /// </summary>
    Task<bool> DiscardAsync(Guid messageId, CancellationToken cancellationToken);
}
