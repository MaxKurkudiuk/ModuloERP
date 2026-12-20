namespace ERP.Modules.Delivery.DTOs;

// Same shape as the other modules' PagedResult (Purchasing/CRM/Finance each
// keep their own copy): Items + paging metadata.
public class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
