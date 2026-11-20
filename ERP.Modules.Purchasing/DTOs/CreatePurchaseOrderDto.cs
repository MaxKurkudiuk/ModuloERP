namespace ERP.Modules.Purchasing.DTOs;

// POST/PUT payload for a purchase order. Reused for both create and draft
// update. UnitCost is optional per line: when omitted the active supplier
// price list is used, and the request fails if no active price exists.
public class CreatePurchaseOrderDto
{
    public int SupplierId { get; set; }
    public int WarehouseId { get; set; }
    public DateOnly? ExpectedDeliveryDate { get; set; }
    public string Notes { get; set; } = string.Empty;
    public List<CreatePurchaseOrderItemDto> Items { get; set; } = new();
}
