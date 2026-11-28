namespace ERP.Modules.CRM.Enums;

/// <summary>
/// Loyalty tier derived from lifetime value (Paid/Shipped revenue only).
/// Thresholds and base discount live in <see cref="LoyaltyTierCatalog"/>.
/// </summary>
public enum LoyaltyTier
{
    Bronze,
    Silver,
    Gold,
    Platinum
}
