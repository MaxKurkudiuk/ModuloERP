using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.Entities;

/// <summary>
/// One ТТН (shipment) created for a sales order (Stage 28). OrderId is a plain
/// cross-schema int - no FK to sales."Orders" (module convention).
/// ProviderShipmentId/LastSyncedAt/Currency arrive with the integration layer
/// (step 2).
/// </summary>
public class Shipment
{
    public int Id { get; set; }

    // Logical reference to sales."Orders".Id - cross-schema, no FK.
    // Unique: one shipment per order, re-creating never duplicates it
    // (idempotency requirement, Stage 28).
    public int OrderId { get; set; }

    // Same-schema reference to delivery."DeliveryProviders" (FK, restrict).
    public int ProviderId { get; set; }

    public string? TrackingNumber { get; set; } // ≤100, unique once assigned

    public ShipmentStatus Status { get; set; } = ShipmentStatus.Created;

    public decimal Cost { get; set; } // numeric(14,2)

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public DeliveryProvider? Provider { get; set; }
}
