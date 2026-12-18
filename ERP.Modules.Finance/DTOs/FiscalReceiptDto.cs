using ERP.Modules.Finance.Enums;

namespace ERP.Modules.Finance.DTOs;

// GET /api/fiscal/receipts row and GET /api/fiscal/receipts/{id} details:
// a fiscal receipt is a summary document (total amount only, no line items),
// so both shapes are identical. Enums stay numeric (no string converter),
// matching the delivery DTOs and the Крок 5 frontend models.
public class FiscalReceiptDto
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public FiscalProvider Provider { get; set; }
    public string? ReceiptNumber { get; set; }
    public string? FiscalSign { get; set; }
    public decimal Amount { get; set; }
    public FiscalReceiptStatus Status { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime SentAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
