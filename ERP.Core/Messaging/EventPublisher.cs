using ERP.Contracts.Common;
using ERP.Core.Services;

namespace ERP.Core.Messaging;

/// <inheritdoc cref="IEventPublisher"/>
/// <remarks>
/// Mode-independent by design (Крок 6 decision D1): every mode journals the
/// contract in the same shape; only the delivery side branches. Keeping one
/// format means the whole default-mode suite exercises the bridge on every
/// outbox-driven test, so a mapping bug can never rot silently.
/// </remarks>
public sealed class EventPublisher(IOutbox outbox) : IEventPublisher
{
    private readonly IOutbox _outbox = outbox;

    public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : IntegrationEvent
        => _outbox.EnqueueAsync(typeof(T).FullName!, message, cancellationToken);
}
