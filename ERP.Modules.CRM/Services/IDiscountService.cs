using ERP.Modules.CRM.Entities;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Resolves the single best discount for an order (Stage 21, Step 4): the tier's
/// base percentage unless an active <see cref="DiscountRule"/> yields a larger
/// amount. The winning rule is snapshotted onto the order by Sales, so editing
/// or deactivating a rule never rewrites history.
/// </summary>
public interface IDiscountService
{
    Task<DiscountResolution> ResolveAsync(
        Customer customer,
        decimal subtotal,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Winning discount for one order. <see cref="RuleId"/> is null when the tier's
/// base discount won; <see cref="Percent"/> is the rule's own percentage for
/// <c>Percent</c> rules and the derived share of the subtotal for <c>Fixed</c> ones.
/// </summary>
public sealed record DiscountResolution(
    int? RuleId,
    string? RuleName,
    decimal Percent,
    decimal Amount);
