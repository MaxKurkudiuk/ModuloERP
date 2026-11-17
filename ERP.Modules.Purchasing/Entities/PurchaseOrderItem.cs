namespace ERP.Modules.Purchasing.Entities;

/// <summary>
/// Purchase order line (Stage 20). Item snapshot fields arrive in step 3.
/// </summary>
public class PurchaseOrderItem
{
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public int ItemId { get; set; } // Logical reference to core."Items".Id
    public int Quantity { get; set; }
    public decimal UnitCost { get; set; } // numeric(14,2)
    public decimal LineTotal { get; set; } // numeric(14,2)

    public PurchaseOrder? PurchaseOrder { get; set; }
}
