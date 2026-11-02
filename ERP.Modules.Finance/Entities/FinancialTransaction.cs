using ERP.Modules.Finance.Enums;

namespace ERP.Modules.Finance.Entities;

/// <summary>
/// Append-only journal of income and expense operations (Stage 19).
/// Rows are never deleted; history is not rewritten.
/// </summary>
public class FinancialTransaction
{
    public int Id { get; set; }
    public TransactionType Type { get; set; } // Income | Expense
    public TransactionCategory Category { get; set; } // Sales | Rent | Salary | Purchase | Refund | Other
    public decimal Amount { get; set; } // numeric(14,2), original currency
    public string Currency { get; set; } = "UAH"; // ISO 4217
    public decimal ExchangeRate { get; set; } = 1m; // UAH per 1 unit of Currency
    public decimal AmountBase { get; set; } // numeric(14,2), fixed UAH equivalent
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
    public string Description { get; set; } = string.Empty; // ≤500
    public int? InvoiceId { get; set; } // Logical reference to finance."Invoices".Id
    public string? SourceKey { get; set; } // e.g. invoice:{id}:income | invoice:{id}:refund
    public string CreatedBy { get; set; } = string.Empty; // ≤256, User.Identity.Name
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
