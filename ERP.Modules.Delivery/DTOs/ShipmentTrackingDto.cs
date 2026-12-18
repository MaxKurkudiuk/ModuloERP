using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.DTOs;

// One append-only status report from the carrier.
public class ShipmentTrackingDto
{
    public int Id { get; set; }
    public ShipmentStatus Status { get; set; }
    public string? StatusDescription { get; set; }
    public string? City { get; set; }
    public string? Warehouse { get; set; }
    public DateTime OccurredAt { get; set; }
}
