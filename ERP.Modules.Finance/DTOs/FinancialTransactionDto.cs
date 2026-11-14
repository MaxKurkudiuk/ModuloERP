using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using System.Text.Json.Serialization;

namespace ERP.Modules.Finance.DTOs;

public class FinancialTransactionDto
{
    public int Id { get; set; }
    public string Type { get; set; } = string.Empty; // Income | Expense
    public string Category { get; set; } = string.Empty; // Sales | Rent | Salary | Purchase | Refund | Other
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public decimal ExchangeRate { get; set; }
    public decimal AmountBase { get; set; }
    public DateTime OccurredAt { get; set; }
    public string Description { get; set; } = string.Empty;
    public int? InvoiceId { get; set; }
    public string? SourceKey { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public static FinancialTransactionDto FromEntity(FinancialTransaction e) => new()
    {
        Id = e.Id,
        Type = e.Type.ToString(),
        Category = e.Category.ToString(),
        Amount = e.Amount,
        Currency = e.Currency,
        ExchangeRate = e.ExchangeRate,
        AmountBase = e.AmountBase,
        OccurredAt = e.OccurredAt,
        Description = e.Description,
        InvoiceId = e.InvoiceId,
        SourceKey = e.SourceKey,
        CreatedBy = e.CreatedBy,
        CreatedAt = e.CreatedAt,
    };
}

public class CreateFinancialTransactionDto
{
    public string Type { get; set; } = string.Empty; // "Income" | "Expense"
    public string Category { get; set; } = string.Empty; // "Sales" | "Rent" | "Salary" | "Purchase" | "Refund" | "Other"
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "UAH";
    public decimal ExchangeRate { get; set; } = 0m;
    public DateTime? OccurredAt { get; set; }
    public string Description { get; set; } = string.Empty;
    public int? InvoiceId { get; set; }
    public string? SourceKey { get; set; }
}

public class TransactionQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 100;
    public string? Type { get; set; } // "Income" | "Expense"
    public string? Category { get; set; }
    public DateTime? FromDate { get; set; }
    public DateTime? ToDate { get; set; }
}

public class FinanceSummaryDto
{
    public decimal Income { get; set; }
    public decimal Expenses { get; set; }
    public decimal NetProfit { get; set; }
    public int InvoicesIssued { get; set; }
    public int InvoicesPaid { get; set; }
    public decimal UnpaidAmount { get; set; }
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
}
