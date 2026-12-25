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
    {
        // Stage 31 Крок 6: stamp the request correlation (X-Correlation-Id)
        // onto the envelope so logs and messages carry it end-to-end. Only
        // an unset id is filled — an explicit call-site value always wins,
        // and background flows (no ambient context) publish untouched.
        if (message.CorrelationId is null && CorrelationContext.CurrentCorrelationId is { } correlationId)
            message.CorrelationId = correlationId;

        return _outbox.EnqueueAsync(typeof(T).FullName!, message, cancellationToken);
    }
}
