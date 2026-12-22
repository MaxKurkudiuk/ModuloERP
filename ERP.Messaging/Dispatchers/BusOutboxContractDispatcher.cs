using ERP.Contracts.Common;
using ERP.Core.Messaging;
using MassTransit;
using Microsoft.Extensions.Logging;

namespace ERP.Messaging.Dispatchers;

/// <inheritdoc cref="IOutboxContractDispatcher"/>
/// <remarks>
/// Broker-only delivery (Messaging:Mode=Broker): the contract goes straight
/// to the bus with its MessageId intact, and the in-process MediatR half is
/// skipped — the Крок 6 checklist removes the cross-context handlers only
/// after the Mode=Broker switchover is stable, so until then Broker mode
/// must not be enabled where side effects matter. The non-generic
/// <c>Publish(object, Type, CancellationToken)</c> overload exists precisely
/// for this runtime-type dispatch (signature verified against the
/// MassTransit 8.5.13 abstractions).
/// </remarks>
public sealed class BusOutboxContractDispatcher(
    IPublishEndpoint publishEndpoint,
    ILogger<BusOutboxContractDispatcher> logger) : IOutboxContractDispatcher
{
    public Task DispatchAsync(IntegrationEvent message, CancellationToken cancellationToken = default)
    {
        BrokerAuditLog.LogPublish(logger, message);
        return publishEndpoint.Publish(message, message.GetType(), cancellationToken);
    }
}
