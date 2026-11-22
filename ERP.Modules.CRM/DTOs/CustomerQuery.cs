using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

// Binds from the query string (GET /api/crm/customers). Paging is clamped in
// the service; null filters mean "no filter". SortBy accepts name (default),
// ltv, lastOrder, created; Desc flips the direction.
public class CustomerQuery
{
    public string? Query { get; set; }
    public CustomerStatus? Status { get; set; }
    public LoyaltyTier? Tier { get; set; }
    public RfmSegment? RfmSegment { get; set; }
    public string? SortBy { get; set; }
    public bool Desc { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}
