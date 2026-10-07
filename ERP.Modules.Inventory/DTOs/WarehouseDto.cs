using System.ComponentModel.DataAnnotations;

namespace ERP.Modules.Inventory.DTOs;

public class WarehouseDto
{
    public int Id { get; set; }

    [Required]
    [MinLength(3)]
    [MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;
}
