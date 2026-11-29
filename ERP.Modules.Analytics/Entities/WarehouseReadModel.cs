namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Read-side snapshot of <c>inventory."Warehouses"</c> (Stage 22). Stock and
/// movement read models denormalize the name so listings stay single-context.
/// </summary>
public class WarehouseReadModel
{
    public int WarehouseId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
