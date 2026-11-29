namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Per-projection watermark (Stage 22). One row per projection
/// (<c>Items</c>, <c>Warehouses</c>, <c>StockLevels</c>, <c>StockMovements</c>,
/// <c>Orders</c>), created uninitialized by the migration and flipped by
/// rebuild/backfill. Also carries the last failure for the status endpoint.
/// </summary>
public class ProjectionCheckpoint
{
    public string Name { get; set; } = string.Empty;
    public int? LastSourceId { get; set; }
    public DateTime? LastSourceAt { get; set; }
    public DateTime? LastSuccessAt { get; set; }
    public string? LastError { get; set; }
    public bool IsInitialized { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
