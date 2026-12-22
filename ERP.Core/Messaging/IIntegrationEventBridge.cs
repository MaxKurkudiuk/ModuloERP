using ERP.Contracts.Common;
using MediatR;

namespace ERP.Core.Messaging;

/// <summary>
/// Maps an integration contract back to its legacy MediatR notification
/// (Stage 30 Крок 6). The in-process delivery paths (BridgeOutboxContractDispatcher
/// and the Dual-mode bus dispatcher in ERP.Messaging) convert each contract so
/// the existing handlers keep working unchanged — Крок 5 already made them thin
/// delegates over the shared services, so both paths share one implementation.
/// </summary>
public interface IIntegrationEventBridge
{
    /// <summary>
    /// Returns the legacy counterpart of <paramref name="message"/>, or
    /// <c>null</c> when the contract has no in-process equivalent:
    /// OrderSubmittedIntegrationEvent is a bus-only fact (the Stage 33
    /// reservation saga keys off it; the in-transaction stock compensation
    /// still runs through OrderCreatedEvent), and future contracts land the
    /// same way until their handlers are migrated.
    /// </summary>
    INotification? ToLegacyMessage(IntegrationEvent message);
}
