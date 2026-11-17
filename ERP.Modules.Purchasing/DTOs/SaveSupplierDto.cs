namespace ERP.Modules.Purchasing.DTOs;

// POST/PUT payload for a supplier. Currency must be one of SupportedCurrencies;
// the service stores Code upper-case and enforces case-insensitive uniqueness.
public class SaveSupplierDto
{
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
    public string Notes { get; set; } = string.Empty;
}
