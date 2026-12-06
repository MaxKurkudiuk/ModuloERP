namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// One bucket of the sales-dynamics chart (Stage 24). <c>Period</c> is
/// <c>yyyy-MM-dd</c> when grouping by day and <c>yyyy-MM</c> when grouping by
/// month; both are UTC buckets, matching the window the client asked for.
/// </summary>
public class SalesDynamicsDto
{
    public string Period { get; set; } = string.Empty;
    public int OrdersCount { get; set; }
    public decimal Revenue { get; set; }
}
