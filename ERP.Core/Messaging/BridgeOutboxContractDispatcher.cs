using ERP.Contracts.Common;
using MediatR;
using Microsoft.Extensions.Logging;

namespace ERP.Core.Messaging;

/// <inheritdoc cref="IOutboxContractDispatcher"/>
/// <remarks>
/// The in-process delivery used whenever the bus is not registered
/// (Messaging:Mode=InProcess or the RabbitMq:Enabled kill-switch), and as the
/// MediatR half of the Dual-mode dispatcher. Publishing goes through
/// AuditNotificationPublisher like any other notification, so the audit trail
/// keeps logging the legacy event names.
/// </remarks>
public sealed class BridgeOutboxContractDispatcher(
    IIntegrationEventBridge bridge,
    IMediator mediator,
    ILogger<BridgeOutboxContractDispatcher> logger) : IOutboxContractDispatcher
{
    public async Task DispatchAsync(
        IntegrationEvent message,
        CancellationToken cancellationToken = default)
    {
        var legacy = bridge.ToLegacyMessage(message);
        if (legacy is null)
        {
            // Bus-only fact (OrderSubmitted until the Stage 33 saga, future
            // contracts likewise): nothing to run in-process, the row closes.
            logger.LogDebug(
                "Contract {ContractType} has no in-process counterpart; " +
                "skipping MediatR delivery.",
                message.GetType().Name);
            return;
        }

        await mediator.Publish(legacy, cancellationToken);
    }
}
