using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.Entities;

/// <summary>
/// Discount rule that can beat the tier's base discount. The best rule for an
/// order (largest amount, then higher priority, then newest) is snapshotted onto
/// the order, so editing a rule never rewrites history.
/// <para>
/// <see cref="Value"/> is <c>numeric(14,2)</c> for both kinds: a percentage
/// (e.g. <c>7.00</c>) when <see cref="Type"/> is Percent, or an absolute UAH
/// amount when Fixed.
/// </para>
/// </summary>
public class DiscountRule
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty; // ≤200, required

    public DiscountType Type { get; set; }

    public decimal Value { get; set; } // numeric(14,2)

    public LoyaltyTier? AppliesToTier { get; set; }

    public RfmSegment? AppliesToSegment { get; set; }

    public decimal? MinOrderAmount { get; set; } // numeric(14,2)

    public DateTime? ValidFrom { get; set; }

    public DateTime? ValidTo { get; set; }

    public int Priority { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
