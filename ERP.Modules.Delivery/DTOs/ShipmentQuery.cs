using ERP.Modules.Delivery.Enums;

namespace ERP.Modules.Delivery.DTOs;

// Binds from the query string (GET /api/delivery/shipments). Paging is clamped
// in the service; null filters mean "no filter".
public class ShipmentQuery
{
    public int? OrderId { get; set; }
    public int? ProviderId { get; set; }
    public ShipmentStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
