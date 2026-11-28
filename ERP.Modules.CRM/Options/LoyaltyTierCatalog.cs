using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.Options;

/// <summary>
/// Loyalty tier business rules (Stage 21, Step 4). <c>MinLifetimeValue</c> is the
/// LTV threshold in UAH (Paid/Shipped revenue only, see Step 5 metrics), and
/// <c>DiscountPercent</c> is the fallback discount when no active
/// <see cref="Entities.DiscountRule"/> beats it.
/// <para>
/// These are product rules, not deployment settings, so they live in code
/// rather than in <see cref="CrmOptions"/>. The UI reads them through
/// <c>GET /api/crm/loyalty/tiers</c> instead of duplicating the numbers.
/// </para>
/// </summary>
public static class LoyaltyTierCatalog
{
    public static IReadOnlyList<LoyaltyTierDefinition> All { get; } =
    [
        new(LoyaltyTier.Bronze, "Бронза", 0m, 0m),
        new(LoyaltyTier.Silver, "Срібло", 10_000m, 3m),
        new(LoyaltyTier.Gold, "Золото", 50_000m, 5m),
        new(LoyaltyTier.Platinum, "Платина", 150_000m, 7m),
    ];

    /// <summary>Highest tier whose LTV threshold the customer has reached.</summary>
    public static LoyaltyTier Resolve(decimal lifetimeValue)
    {
        var tier = LoyaltyTier.Bronze;

        foreach (var definition in All)
        {
            if (lifetimeValue < definition.MinLifetimeValue)
            {
                break;
            }

            tier = definition.Tier;
        }

        return tier;
    }

    public static decimal BaseDiscountPercent(LoyaltyTier tier) =>
        All.First(t => t.Tier == tier).DiscountPercent;

    public static string UkrainianName(LoyaltyTier tier) =>
        All.First(t => t.Tier == tier).Name;
}

public sealed record LoyaltyTierDefinition(
    LoyaltyTier Tier,
    string Name,
    decimal MinLifetimeValue,
    decimal DiscountPercent);
