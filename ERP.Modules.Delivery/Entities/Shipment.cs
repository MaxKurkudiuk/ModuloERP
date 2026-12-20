using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.Entities;

/// <summary>
/// One ТТН (shipment) created for a sales order (Stage 28). OrderId is a plain
/// cross-schema int - no FK to sales."Orders" (module convention).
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

    // Identifier inside the carrier's system (NP "Ref"/"IntDocNumber"), needed
    // to ask for the status later (≤100).
    public string? ProviderShipmentId { get; set; }

    public ShipmentStatus Status { get; set; } = ShipmentStatus.Created;

    public decimal Cost { get; set; } // numeric(14,2)
    public string Currency { get; set; } = "UAH"; // ≤3, ISO-4217

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    // Last successful status poll; null until the carrier was asked anything.
    public DateTime? LastSyncedAt { get; set; }

    public DeliveryProvider? Provider { get; set; }
}
