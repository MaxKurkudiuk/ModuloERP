using ERP.Contracts.Common;

namespace ERP.Core.Messaging;

/// <summary>
/// Delivery side for contract-shaped journal rows (Stage 30 Крок 6, decision
/// D1). <see cref="Services.OutboxProcessor"/> resolves each row's stored
/// type: legacy rows keep their MediatR dispatch unchanged (backward compat
/// with rows enqueued before the publisher migration), contract rows arrive
/// here. Implementations: <see cref="BridgeOutboxContractDispatcher"/>
/// (in-process: bridge → MediatR) plus the Broker/Dual dispatchers in
/// ERP.Messaging; MessagingExtension registers the right one for the
/// effective mode.
/// </summary>
public interface IOutboxContractDispatcher
{
    Task DispatchAsync(IntegrationEvent message, CancellationToken cancellationToken = default);
}
