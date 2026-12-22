using ERP.Core.Events;
using ERP.Modules.Inventory.Services;
using MediatR;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Stage 31 Крок 3: the MediatR half of the post-commit fact cascade for a
/// committed order. The in-transaction <see cref="OrderCreatedEventHandler"/>
/// cannot journal the stock-level/movement facts (decision D1 — a rollback
/// would leave phantom rows), so the post-commit OrderCommitted fact triggers
/// the publication: the ORDER-{orderId} journal rows + absolute levels per
/// item (<see cref="IOrderStockFactsPublisher"/>).
/// <para>
/// Dual mode runs this handler AND
/// <see cref="Consumers.InventoryOrderCommittedConsumer"/>; both publish —
/// the facts are idempotent (movement keyed by MovementId, level absolute).
/// A publication failure propagates to the journal retry; the order itself is
/// committed and unaffected.
/// </para>
/// </summary>
public class OrderCommittedEventHandler(IOrderStockFactsPublisher stockFacts)
    : INotificationHandler<OrderCommittedEvent>
{
    public Task Handle(OrderCommittedEvent notification, CancellationToken cancellationToken)
        => stockFacts.PublishOrderDeductionFactsAsync(
            notification.OrderId,
            notification.WarehouseId,
            notification.Items.Select(i => i.ItemId).ToList(),
            cancellationToken);
}
