using ERP.Modules.Finance.Enums;

namespace ERP.Modules.Finance.Entities;

/// <summary>
/// Fiscal receipt for a paid order (Stage 28 step 3): one row per order
/// (unique <see cref="OrderId"/>), issued through a ПРРО when the order moves
/// to Paid. OrderId is a plain cross-schema int - no FK to sales."Orders"
/// (module convention).
/// </summary>
public class FiscalReceipt
{
    public int Id { get; set; }
    public int OrderId { get; set; } // Logical reference to sales."Orders".Id (unique)

    public FiscalProvider Provider { get; set; } = FiscalProvider.Checkbox;

    // Assigned by the provider on success; null while the receipt is Failed.
    public string? ReceiptNumber { get; set; } // ≤100
    public string? FiscalSign { get; set; } // ≤200, fiscal sign / check identifier
    public decimal Amount { get; set; } // numeric(14,2), the order total
    public FiscalReceiptStatus Status { get; set; } = FiscalReceiptStatus.Sent;

    // Provider error (≤2000, truncated); only meaningful while Failed.
    public string? ErrorMessage { get; set; }

    public DateTime SentAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
