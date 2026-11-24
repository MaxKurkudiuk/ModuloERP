using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

/// <summary>
/// One loyalty tier from <see cref="Options.LoyaltyTierCatalog"/> (Stage 21, Step 4).
/// The UI renders the table from this endpoint instead of hard-coding thresholds.
/// </summary>
public class LoyaltyTierDto
{
    public LoyaltyTier Tier { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal MinLifetimeValue { get; set; }
    public decimal DiscountPercent { get; set; }
}
