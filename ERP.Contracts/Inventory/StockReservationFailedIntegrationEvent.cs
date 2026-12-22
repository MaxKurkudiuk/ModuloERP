using ERP.Contracts.Common;

namespace ERP.Contracts.Inventory;

/// <summary>
/// Published by Inventory when the reservation for an order fails (insufficient
/// stock or a warehouse error). New contract from the roadmap catalog (consumer:
/// Sales) — it drives the future saga compensation path in Sales (Stage 33).
/// OccurredAt = the failure moment.
/// </summary>
public sealed record StockReservationFailedIntegrationEvent : IntegrationEvent
{
    public int OrderId { get; init; }
    public int WarehouseId { get; init; }
    public string Reason { get; init; } = string.Empty;
}
