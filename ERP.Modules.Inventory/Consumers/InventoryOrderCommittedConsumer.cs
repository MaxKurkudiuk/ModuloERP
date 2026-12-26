using ERP.Contracts.Sales;
using ERP.Modules.Inventory.Services;
using MassTransit;

namespace ERP.Modules.Inventory.Consumers;

/// <summary>
/// Integration consumer for <see cref="OrderCommittedIntegrationEvent"/>
/// (Stage 31 Крок 3): the bus half of the post-commit fact cascade — publishes
/// the ORDER-{orderId} movement facts + absolute stock levels for the
/// Analytics projections via <see cref="IOrderStockFactsPublisher"/>. The
/// legacy MediatR handler runs the same code in InProcess/Dual; the facts are
/// idempotent, so the Dual double-delivery is harmless.
/// <para>
/// Error policy: failures propagate — MassTransit retries and eventually
/// dead-letters. The order itself is committed and unaffected.
/// </para>
/// </summary>
public class InventoryOrderCommittedConsumer(IOrderStockFactsPublisher stockFacts)
    : IConsumer<OrderCommittedIntegrationEvent>
{
    public Task Consume(ConsumeContext<OrderCommittedIntegrationEvent> context)
    {
        var message = context.Message;

        return stockFacts.PublishOrderDeductionFactsAsync(
            message.OrderId,
            message.WarehouseId,
            message.Items.Select(i => i.ItemId).ToList(),
            context.CancellationToken);
    }
}
