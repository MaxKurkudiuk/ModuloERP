using System.ComponentModel.DataAnnotations;

namespace ERP.Modules.Inventory.DTOs;

public class AdjustStockDto
{
    [Required]
    public int WarehouseId { get; set; }

    [Required]
    public int ItemId { get; set; }

    [Range(0, int.MaxValue)]
    public int Quantity { get; set; }
}
