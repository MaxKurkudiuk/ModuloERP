namespace ERP.Core.DTOs;

/// <summary>
/// One page of results. Mirrors the per-module <c>PagedResult&lt;T&gt;</c>
/// shapes (Inventory/Sales/CRM/...) so Core-hosted admin endpoints follow the
/// same contract without depending on a module assembly.
/// </summary>
public class PagedResult<T>
{
    public IReadOnlyList<T> Items { get; set; } = Array.Empty<T>();
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
}
