using ERP.Contracts.Sales;
using ERP.Modules.Inventory.Services;
using MassTransit;

namespace ERP.Modules.Inventory.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCancelledIntegrationEvent"/>
/// (Stage 30 Крок 5): returns the cancelled order's items to the warehouse via
/// <see cref="IStockReturnService"/>, the same implementation the legacy
/// MediatR handler uses.
/// <para>
/// Idempotency key: the "ORD-{orderId}" movement Reference (added by Крок 5 —
/// the legacy in-transaction path relied on the Sales rollback instead) — a
/// redelivered cancellation event is a no-op; the unique (Reference, ItemId)
/// index guards the race between simultaneous deliveries.
/// </para>
/// <para>
/// Error policy: a missing warehouse or a DB failure propagates — MassTransit
/// retries and eventually dead-letters. Deviation from the legacy path (which
/// aborted the Sales cancellation transaction with a 404): a post-commit
/// consumer cannot roll Sales back (approved Крок 5 deviation).
/// </para>
/// <para>
/// Stage 31 Крок 3: after the return, the consumer also publishes the
/// cancellation facts (ORD-{orderId} movement rows + absolute levels) to the
/// Analytics projections; the legacy OrderCancelledCommittedEventHandler runs
/// the same publication in InProcess/Dual. The facts are idempotent.
/// </para>
/// </summary>
public class InventoryOrderCancelledConsumer(
    IStockReturnService stockReturn,
    IOrderStockFactsPublisher stockFacts)
    : IConsumer<OrderCancelledIntegrationEvent>
{
    public async Task Consume(ConsumeContext<OrderCancelledIntegrationEvent> context)
    {
        var message = context.Message;

        await stockReturn.ReturnOrderStockAsync(
            message.OrderId,
            message.WarehouseId,
            message.Items.Select(i => new StockReturnLine(i.ItemId, i.Quantity)).ToList(),
            context.CancellationToken);

        await stockFacts.PublishCancellationFactsAsync(
            message.OrderId,
            message.WarehouseId,
            message.Items.Select(i => i.ItemId).ToList(),
            context.CancellationToken);
    }
}
