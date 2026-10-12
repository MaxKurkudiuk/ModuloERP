using System.ComponentModel.DataAnnotations;

namespace ERP.Modules.Sales.DTOs;

public class CreateOrderDto
{
    /// <summary>
    /// Customer data (name, phone, address) as a free-form object.
    /// Serialized to the JSONB CustomerInfo column by SalesService,
    /// so the database schema never changes when new fields appear.
    /// </summary>
    [Required]
    public Dictionary<string, string> CustomerInfo { get; set; } = [];

    [Required]
    [MinLength(1, ErrorMessage = "Order must contain at least one item.")]
    public List<CreateOrderItemDto> Items { get; set; } = [];

    /// <summary>
    /// Warehouse the goods ship from. Sent to Inventory via OrderCreatedEvent (Stage 10);
    /// Sales never touches stock tables directly.
    /// </summary>
    [Range(1, int.MaxValue, ErrorMessage = "Оберіть склад для відвантаження.")]
    public int WarehouseId { get; set; }
}
