namespace ERP.Modules.CRM.DTOs;

// Local copy of the paging envelope, matching the Inventory/Purchasing shape so
// the Angular list components can reuse their paging logic.
public class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; set; } = Array.Empty<T>();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
