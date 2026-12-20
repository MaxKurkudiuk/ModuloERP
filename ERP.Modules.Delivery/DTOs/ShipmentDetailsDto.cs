using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.DTOs;

// GET /api/delivery/shipments/{id}: the shipment plus its status history,
// newest first.
public class ShipmentDetailsDto
{
    public int Id { get; set; }
    public int OrderId { get; set; }

    public int ProviderId { get; set; }
    public string ProviderName { get; set; } = string.Empty;
    public DeliveryProviderCode ProviderCode { get; set; }

    public string? TrackingNumber { get; set; }
    public string? ProviderShipmentId { get; set; }

    public ShipmentStatus Status { get; set; }
    public decimal Cost { get; set; }
    public string Currency { get; set; } = "UAH";

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? LastSyncedAt { get; set; }

    public List<ShipmentTrackingDto> Tracking { get; set; } = [];
}
