using ERP.Contracts.Common;
using ERP.Core.Messaging;
using MassTransit;

namespace ERP.Messaging.Dispatchers;

/// <inheritdoc cref="IOutboxContractDispatcher"/>
/// <remarks>
/// Transition delivery (Messaging:Mode=Dual): both halves run — the Core
/// bridge dispatcher first (MediatR; availability: a broker outage must not
/// stall local side effects), then the bus. Either half failing fails the
/// row and the processor retries it, so a half may run twice; that is the
/// documented Dual-mode contract — handlers and consumers are idempotent at
/// business level (Крок 5 natural keys). The MediatR half stays the very
/// <see cref="BridgeOutboxContractDispatcher"/> used in InProcess mode, so
/// both paths share one mapping and one audit trail.
/// </remarks>
public sealed class DualOutboxContractDispatcher(
    BridgeOutboxContractDispatcher inProcess,
    IPublishEndpoint publishEndpoint) : IOutboxContractDispatcher
{
    public async Task DispatchAsync(IntegrationEvent message, CancellationToken cancellationToken = default)
    {
        await inProcess.DispatchAsync(message, cancellationToken);
        await publishEndpoint.Publish(message, message.GetType(), cancellationToken);
    }
}
