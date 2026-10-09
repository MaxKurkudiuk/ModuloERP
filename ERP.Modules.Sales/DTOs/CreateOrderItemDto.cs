using System.ComponentModel.DataAnnotations;

namespace ERP.Modules.Sales.DTOs;

public class CreateOrderItemDto
{
    /// <summary>Logical reference to core_items.Id (see OrderItem.ItemId).</summary>
    [Required]
    [Range(1, int.MaxValue)]
    public int ItemId { get; set; }

    [Required]
    [Range(1, int.MaxValue, ErrorMessage = "Quantity must be greater than zero.")]
    public int Quantity { get; set; }
}
