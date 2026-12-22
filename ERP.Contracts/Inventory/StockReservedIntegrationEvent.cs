using ERP.Contracts.Common;

namespace ERP.Contracts.Inventory;

/// <summary>
/// Published by Inventory when the stock for an order is reserved successfully.
/// New contract from the roadmap catalog (consumer: Sales) — it drives the future
/// OrderFulfillmentSaga in Sales (Stage 33). OccurredAt = the reservation moment.
/// </summary>
public sealed record StockReservedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int WarehouseId { get; init; }
}
