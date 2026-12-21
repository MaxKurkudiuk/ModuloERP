namespace ERP.Messaging.Options;

/// <summary>
/// Bus behaviour switch (Stage 30, Крок 3), bound from the <c>Messaging</c>
/// section. Transport credentials and tuning stay in <see cref="RabbitMqOptions"/>
/// (section <c>RabbitMq</c>); the Крок 1 review asked to avoid two sources of
/// truth, so the plan's <c>Enabled</c>/<c>RetryLimit</c>/<c>PrefetchCount</c>
/// members are served by the already-committed <c>RabbitMq</c> section instead.
/// </summary>
public class MessagingOptions
{
    public const string SectionName = "Messaging";

    /// <summary>
    /// How cross-context events flow. <see cref="MessagingMode.InProcess"/> is
    /// the default and keeps the MediatR-only behaviour; <c>Broker</c> routes
    /// through the bus; <c>Dual</c> does both (the Крок 6 transition mode).
    /// </summary>
    public MessagingMode Mode { get; set; } = MessagingMode.InProcess;

    /// <summary>
    /// Enable the MassTransit EF outbox for the publishing contexts. Consumed
    /// in Крок 4, when <c>IOutbox.EnqueueAsync</c> moves onto the bus outbox.
    /// </summary>
    public bool OutboxEnabled { get; set; }
}

/// <summary>Event-flow mode for the transitional period (Stage 30, Крок 6).</summary>
public enum MessagingMode
{
    /// <summary>MediatR only; the bus is never started.</summary>
    InProcess,

    /// <summary>Bus only; MediatR handlers for cross-context events are removed.</summary>
    Broker,

    /// <summary>Both paths; handlers must be idempotent.</summary>
    Dual,
}
