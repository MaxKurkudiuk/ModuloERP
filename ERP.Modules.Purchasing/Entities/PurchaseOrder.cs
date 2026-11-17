using ERP.Modules.Purchasing.Enums;

namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Purchase order header (Stage 20). Supplier/warehouse are logical references;
/// supplier name and per-line item code/name are snapshotted so history survives
/// master-data changes. Number is assigned after insert: PO-{yyyy}-{id:D6}.
/// </summary>
public class PurchaseOrder
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty; // PO-{yyyy}-{id:D6}, unique
    public int SupplierId { get; set; }
    public string SupplierName { get; set; } = string.Empty; // Snapshot
    public int WarehouseId { get; set; }
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public PurchaseOrderSource Source { get; set; } = PurchaseOrderSource.Manual;
    public string Currency { get; set; } = "UAH"; // Supplier currency
    public decimal Subtotal { get; set; } // numeric(14,2)
    public decimal TotalAmount { get; set; } // numeric(14,2)
    public DateOnly? ExpectedDeliveryDate { get; set; } // date
    public string Notes { get; set; } = string.Empty; // ≤1000
    public string CreatedBy { get; set; } = string.Empty; // Actor (email) or "system"
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? OrderedAt { get; set; }
    public DateTime? ReceivedAt { get; set; }
    public DateTime? CancelledAt { get; set; }

    public List<PurchaseOrderItem> Items { get; set; } = new();
}
