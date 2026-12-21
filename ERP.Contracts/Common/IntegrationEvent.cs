namespace ERP.Contracts.Common;

/// <summary>
/// Base envelope for every integration event that crosses a context or service
/// boundary (Stage 30 Крок 2). Contracts are immutable records carrying only
/// primitives and own DTOs — never EF entities or another module's types.
/// <para>
/// Versioning rule: backward-compatible changes only add fields; incompatible
/// changes introduce a new type (<c>...V2IntegrationEvent</c>) and run publisher
/// and consumer in parallel until the old version is retired.
/// </para>
/// <para>
/// <see cref="OccurredAt"/> is the single fact timestamp: the event-specific
/// moment names used by the legacy in-process events and the planned contracts
/// (CancelledAt, PaidAt, IssuedAt, ChangedAt, ReceivedAt, RegisteredAt, CreatedAt)
/// map onto it — publishers set it to that moment.
/// </para>
/// </summary>
public abstract record IntegrationEvent
{
    public Guid MessageId { get; init; } = Guid.NewGuid();
    public DateTime OccurredAt { get; init; } = DateTime.UtcNow;
    public string? CorrelationId { get; init; }
    public string? CausationId { get; init; }
}
