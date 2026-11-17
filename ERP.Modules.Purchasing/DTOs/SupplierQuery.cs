namespace ERP.Modules.Purchasing.DTOs;

// Binds from the query string (GET /api/purchasing/suppliers).
// Paging is clamped in the service; null Active means "no filter".
public class SupplierQuery
{
    public string? Query { get; set; }
    public bool? Active { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
