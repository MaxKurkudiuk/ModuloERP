namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Dashboard/analytics projection of a Sales order (Stage 22). Deliberately
/// does not replace <c>GET /api/orders</c>: Sales keeps read-your-writes, and
/// this row is refreshed after commit by the projection handlers. Since
/// Stage 31 Крок 3 the status is the Analytics-owned enum mirror (same
/// member names — the stored strings are unchanged).
/// </summary>
public class OrderReadModel
{
    public int OrderId { get; set; }
    public int UserId { get; set; }

    public int? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;

    public OrderStatus Status { get; set; }
    public int WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;

    public decimal TotalAmount { get; set; }
    public int ItemsCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
