namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Purchase order line (Stage 20). Item code/name are snapshots taken when the
/// line is created so the document stays readable after catalog changes.
/// </summary>
public class PurchaseOrderItem
{
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public int ItemId { get; set; } // Logical reference to core."Items".Id
    public string ItemCode { get; set; } = string.Empty; // Snapshot, ≤50
    public string ItemName { get; set; } = string.Empty; // Snapshot, ≤200
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; } // numeric(14,2)
    public decimal LineTotal { get; set; } // numeric(14,2)

    public PurchaseOrder? PurchaseOrder { get; set; }
}
