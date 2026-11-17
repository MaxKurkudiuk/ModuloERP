using ERP.Modules.Purchasing.Enums;

namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Purchase order header (Stage 20). Supplier/warehouse are logical references;
/// supplier name and per-line item code/name are snapshotted in later steps so
/// history survives master-data changes.
/// </summary>
public class PurchaseOrder
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty; // PO-{yyyy}-{id:D6}, unique
    public int SupplierId { get; set; }
    public int WarehouseId { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public string Currency { get; set; } = "UAH"; // Supplier currency
    public decimal Subtotal { get; set; } // numeric(14,2)
    public decimal TotalAmount { get; set; } // numeric(14,2)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<PurchaseOrderItem> Items { get; set; } = new();
}
