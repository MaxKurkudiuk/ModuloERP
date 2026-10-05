namespace ERP.Core.Entities;

public class CoreItem
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;    // SKU or code
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = "Product"; // 'Product', 'Service', 'Asset'
    public decimal BasePrice { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
