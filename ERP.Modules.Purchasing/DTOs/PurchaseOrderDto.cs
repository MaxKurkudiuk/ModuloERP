using ERP.Modules.Purchasing.Enums;

namespace ERP.Modules.Purchasing.DTOs;

// Listing row (GET /api/purchasing/orders). Status/Source serialize as their
// numeric enum values (the API has no global string-enum converter).
public class PurchaseOrderDto
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty;
    public int WarehouseId { get; set; }
    public PurchaseOrderStatus Status { get; set; }
    public PurchaseOrderSource Source { get; set; }
    public string Currency { get; set; } = "UAH";
    public decimal Subtotal { get; set; }
    public decimal TotalAmount { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public int ItemCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? OrderedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
}
