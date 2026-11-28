using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.Entities;

/// <summary>
/// Loyalty balance and tier for a customer. One account per customer.
/// Concurrency is enforced through PostgreSQL's <c>xmin</c> system column
/// (configured with <c>UseXminAsConcurrencyToken</c>), so concurrent point
/// redemptions cannot silently overwrite each other.
/// </summary>
public class LoyaltyAccount
{
    public int Id { get; set; }

    public int CustomerId { get; set; } // unique

    public int PointsBalance { get; set; }

    public LoyaltyTier Tier { get; set; } = LoyaltyTier.Bronze;

    public int TotalEarned { get; set; }

    public int TotalRedeemed { get; set; }

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Customer? Customer { get; set; }
}
