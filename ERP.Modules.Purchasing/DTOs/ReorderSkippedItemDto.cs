namespace ERP.Modules.Purchasing.DTOs;

// A triggered rule that could not become an order line, with the reason shown
// to the user ("Немає прайсу", "Вже є відкрите замовлення").
public class ReorderSkippedItemDto
{
    public int RuleId { get; set; }
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = "—";
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = "—";
    public string ItemName { get; set; } = "—";
    public string Reason { get; set; } = string.Empty;
}
