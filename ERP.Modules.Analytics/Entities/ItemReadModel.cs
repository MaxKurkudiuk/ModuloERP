namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Read-side snapshot of <c>core."Items"</c> (Stage 22). Keyed by the source id;
/// no FK across schemas. Names/codes are copied at projection time so the
/// dashboard and stock screens never join the core context.
/// </summary>
public class ItemReadModel
{
    public int ItemId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public decimal BasePrice { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
