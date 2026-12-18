using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.Entities;

/// <summary>
/// Append-only status history for a shipment (Stage 28): one row per sync or
/// API hit, as reported by the carrier.
/// </summary>
public class ShipmentTracking
{
    public int Id { get; set; }

    // Same-schema child of delivery."Shipments" (FK, cascade).
    public int ShipmentId { get; set; }

    public ShipmentStatus Status { get; set; }

    // Carrier's own wording for the status (≤500), plus the location details
    // it reports (city ≤100, branch/warehouse ≤200).
    public string? StatusDescription { get; set; }
    public string? City { get; set; }
    public string? Warehouse { get; set; }

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Shipment? Shipment { get; set; }
}
