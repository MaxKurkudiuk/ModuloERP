using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.Entities;

/// <summary>
/// Append-only loyalty ledger. Every balance change is one row here; the
/// <see cref="LoyaltyAccount"/> balance is never written without a matching entry.
/// <para>
/// For order-driven entries <see cref="OrderId"/> is set and the pair
/// <c>(OrderId, Type)</c> is unique, which makes repeated event handling
/// idempotent. <see cref="Points"/> is always positive; <see cref="Type"/>
/// determines the direction.
/// </para>
/// </summary>
public class LoyaltyTransaction
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public int? OrderId { get; set; } // null for manual Adjust

    public LoyaltyTransactionType Type { get; set; }

    public int Points { get; set; } // always > 0

    public string? Reason { get; set; } // ≤500; required for Adjust

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Customer? Customer { get; set; }
}
