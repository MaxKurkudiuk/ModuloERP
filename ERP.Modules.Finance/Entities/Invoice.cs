using ERP.Modules.Finance.Enums;

namespace ERP.Modules.Finance.Entities;

/// <summary>
/// Sales invoice generated automatically from a committed order (Stage 19).
/// Immutable snapshot of the order totals and customer at the time of issue.
/// </summary>
public class Invoice
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty; // INV-{yyyy}-{orderId:D6}
    public int OrderId { get; set; } // Logical reference to sales."Orders".Id
    public string CustomerName { get; set; } = string.Empty; // Extracted from CustomerInfo for listing/sorting
    public string CustomerInfo { get; set; } = string.Empty; // JSONB snapshot { name, phone }
    public string Currency { get; set; } = "UAH";
    public decimal ExchangeRate { get; set; } = 1m;
    public decimal Subtotal { get; set; } // numeric(14,2)
    public decimal TotalAmount { get; set; } // numeric(14,2)
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Issued;
    public DateTime IssuedAt { get; set; } = DateTime.UtcNow;
    public DateTime DueAt { get; set; } // IssuedAt + 14 days
    public DateTime? PaidAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
