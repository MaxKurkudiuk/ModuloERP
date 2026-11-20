namespace ERP.Modules.Purchasing.DTOs;

// Supplier card (GET /api/purchasing/suppliers/{id}): full terms + current
// price list with catalog codes/names joined from Core.
public class SupplierDetailsDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ContactPerson { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Phone { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public int PaymentTermsDays { get; set; }
    public string DeliveryTerms { get; set; } = string.Empty;
    public decimal MinOrderAmount { get; set; }
    public string Currency { get; set; } = "UAH";
    public int LeadTimeDays { get; set; }
    public bool IsActive { get; set; }
    public string Notes { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public IReadOnlyList<SupplierItemDto> Items { get; set; } = Array.Empty<SupplierItemDto>();
}
