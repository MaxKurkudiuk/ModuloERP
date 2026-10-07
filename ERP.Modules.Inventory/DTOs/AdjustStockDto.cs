using System.ComponentModel.DataAnnotations;

namespace ERP.Modules.Inventory.DTOs;

public class AdjustStockDto
{
    [Required]
    public int WarehouseId { get; set; }

    [Required]
    public int ItemId { get; set; }

    // Signed delta: positive = receive (прийом), negative = write-off (списання).
    // The floor (resulting stock >= 0) is enforced by InventoryService.
    public int Quantity { get; set; }
}
