using ERP.Contracts.Common;

namespace ERP.Core.Messaging;

/// <summary>
/// Publish-point facade for integration facts (Stage 30 Крок 6, decision D1).
/// Call sites build an <see cref="IntegrationEvent"/> contract and hand it
/// here; the publisher journals it through the Stage 23 outbox regardless of
/// <c>Messaging:Mode</c>, and the delivery side (OutboxProcessor →
/// <see cref="IOutboxContractDispatcher"/>) decides whether the fact reaches
/// the in-process handlers, the bus, or both.
/// </summary>
/// <remarks>
/// The in-transaction synchronous publishes (OrderCreatedEvent / OrderCancelledEvent
/// stock compensation) deliberately do NOT go through this facade — their
/// rollback coupling with the Sales transaction is the whole point, and they
/// stay on raw <c>IMediator.Publish</c> until the Stage 33 reservation saga.
/// </remarks>
public interface IEventPublisher
{
    /// <summary>
    /// Journals <paramref name="message"/> for delivery per the effective mode.
    /// A failure here must not turn a committed business change into a 500 —
    /// call sites keep their try/catch + warning-log pattern (repair paths:
    /// invoice /sync, PO /repost, Admin outbox retry).
    /// </summary>
    Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : IntegrationEvent;
}
