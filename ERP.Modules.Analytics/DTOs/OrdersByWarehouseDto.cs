namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Orders and revenue for one warehouse over the requested window (Stage 24),
/// read from the <c>analytics</c> read models.
/// </summary>
public class OrdersByWarehouseDto
{
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public int OrderCount { get; set; }
    public decimal Revenue { get; set; }
}
