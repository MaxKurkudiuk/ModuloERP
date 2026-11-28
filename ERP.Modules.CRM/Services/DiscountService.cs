using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.CRM.Options;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Discount resolution (Stage 21, Step 4). Only one discount applies to an
/// order: the tier's base percentage, or the single most valuable active rule.
/// Rules are compared by resulting amount, then <see cref="DiscountRule.Priority"/>,
/// then the newer rule. A rule that merely ties the base tier discount wins,
/// because it is an explicit campaign and its name is worth snapshotting.
/// </summary>
public class DiscountService(CrmDbContext crmDb) : IDiscountService
{
    private readonly CrmDbContext _crmDb = crmDb;

    public async Task<DiscountResolution> ResolveAsync(
        Customer customer,
        decimal subtotal,
        CancellationToken cancellationToken = default)
    {
        if (subtotal <= 0)
        {
            return new DiscountResolution(null, null, 0m, 0m);
        }

        var tier = customer.LoyaltyAccount?.Tier ?? LoyaltyTier.Bronze;
        var basePercent = LoyaltyTierCatalog.BaseDiscountPercent(tier);
        var baseAmount = Round(subtotal * basePercent / 100m);

        var now = DateTime.UtcNow;

        // Date/tier/segment/threshold filters run in SQL; the amounts are
        // computed in memory so rounding matches the order's numeric(10,2).
        var rules = await _crmDb.DiscountRules
            .AsNoTracking()
            .Where(r => r.IsActive
                && (r.ValidFrom == null || r.ValidFrom <= now)
                && (r.ValidTo == null || r.ValidTo >= now)
                && (r.AppliesToTier == null || r.AppliesToTier == tier)
                && (r.AppliesToSegment == null || r.AppliesToSegment == customer.RfmSegment)
                && (r.MinOrderAmount == null || r.MinOrderAmount <= subtotal))
            .ToListAsync(cancellationToken);

        DiscountRule? best = null;
        var bestAmount = 0m;

        foreach (var rule in rules)
        {
            var amount = rule.Type == DiscountType.Percent
                ? Round(subtotal * rule.Value / 100m)
                : Round(rule.Value);

            if (best is null
                || amount > bestAmount
                || (amount == bestAmount
                    && (rule.Priority > best.Priority
                        || (rule.Priority == best.Priority && rule.Id > best.Id))))
            {
                best = rule;
                bestAmount = amount;
            }
        }

        if (best is null || bestAmount < baseAmount)
        {
            return new DiscountResolution(null, null, basePercent, baseAmount);
        }

        var capped = Math.Min(bestAmount, subtotal);
        var percent = best.Type == DiscountType.Percent
            ? best.Value
            : Round(capped / subtotal * 100m);

        return new DiscountResolution(best.Id, best.Name, percent, capped);
    }

    private static decimal Round(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
