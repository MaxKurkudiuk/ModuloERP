namespace ERP.Modules.Purchasing.DTOs;

// Binds from the query string (GET /api/purchasing/reorder-rules). Rules are a
// small configuration table, so the list is not paged; null filters mean
// "no filter".
public class ReorderRuleQuery
{
    public bool? Active { get; set; }
    public int? WarehouseId { get; set; }
    public int? SupplierId { get; set; }
}
