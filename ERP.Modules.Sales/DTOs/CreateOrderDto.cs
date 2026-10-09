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
}
