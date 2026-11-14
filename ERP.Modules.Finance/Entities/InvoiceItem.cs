using ERP.Modules.Finance.Enums;

namespace ERP.Modules.Finance.Entities;

/// <summary>
/// Historical snapshot of an invoice line item (Stage 19).
/// </summary>
public class InvoiceItem
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public int ItemId { get; set; } // Logical reference to core_items.Id
    public string ItemCode { get; set; } = string.Empty;
    public string ItemName { get; set; } = string.Empty;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; } // numeric(14,2)
    public decimal LineTotal { get; set; } // numeric(14,2)

    // Navigation only within its own module
    public Invoice? Invoice { get; set; }
}
