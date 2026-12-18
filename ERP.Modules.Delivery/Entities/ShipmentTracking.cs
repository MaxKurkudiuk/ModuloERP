using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.Entities;

/// <summary>
/// Append-only status history for a shipment (Stage 28): one row per sync or
/// API hit. StatusDescription/City/Warehouse arrive with the integration
/// layer (step 2).
/// </summary>
public class ShipmentTracking
{
    public int Id { get; set; }

    // Same-schema child of delivery."Shipments" (FK, cascade).
    public int ShipmentId { get; set; }

    public ShipmentStatus Status { get; set; }

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Shipment? Shipment { get; set; }
}
