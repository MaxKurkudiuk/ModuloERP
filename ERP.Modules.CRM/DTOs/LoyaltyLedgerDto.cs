using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

// GET /api/crm/customers/{id}/loyalty - balance plus the append-only ledger,
// newest first. Written only by LoyaltyService (Step 4) and the event handlers
// (Step 5); Step 2 exposes the read side.
public class LoyaltyLedgerDto
{
    public int CustomerId { get; set; }
    public int PointsBalance { get; set; }
    public LoyaltyTier Tier { get; set; }
    public int TotalEarned { get; set; }
    public int TotalRedeemed { get; set; }
    public IReadOnlyList<LoyaltyTransactionDto> Transactions { get; set; } =
        Array.Empty<LoyaltyTransactionDto>();
}

public class LoyaltyTransactionDto
{
    public int Id { get; set; }
    public int? OrderId { get; set; }
    public LoyaltyTransactionType Type { get; set; }
    public int Points { get; set; }
    public string? Reason { get; set; }
    public DateTime CreatedAt { get; set; }
}
