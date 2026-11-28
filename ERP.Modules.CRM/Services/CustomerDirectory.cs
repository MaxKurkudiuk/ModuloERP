using ERP.Core.Contracts;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Enums;
using ERP.Modules.CRM.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// CRM implementation of the read-side customer lookup used by Sales
/// (Stage 21, Step 4).
/// <para>
/// The quote is a pure function of the customer, the subtotal and the requested
/// points: it never writes, so it is safe to call inside the Sales transaction
/// and safe to expose as a live preview. Point <em>reservation</em> happens
/// post-commit in the Step 5 <c>OrderCommittedEvent</c> handler, which is why a
/// rolled-back order can never strand points.
/// </para>
/// <para>
/// A missing <c>LoyaltyAccount</c> falls back to Bronze/0 instead of creating a
/// row; every customer created through the API (and every migrated legacy
/// customer) already has one.
/// </para>
/// </summary>
public class CustomerDirectory(
    CrmDbContext crmDb,
    IDiscountService discounts,
    IOptions<CrmOptions> options) : ICustomerDirectory
{
    private readonly CrmDbContext _crmDb = crmDb;
    private readonly IDiscountService _discounts = discounts;
    private readonly CrmOptions _options = options.Value;

    public async Task<OrderCustomerQuote> GetForOrderAsync(
        int customerId,
        decimal subtotal,
        int redeemPoints,
        CancellationToken cancellationToken = default)
    {
        if (subtotal < 0)
        {
            throw new InvalidOperationException("Сума замовлення не може бути від'ємною.");
        }

        var customer = await _crmDb.Customers
            .AsNoTracking()
            .Include(c => c.LoyaltyAccount)
            .FirstOrDefaultAsync(c => c.Id == customerId, cancellationToken)
            ?? throw new KeyNotFoundException($"Клієнта з Id={customerId} не знайдено.");

        if (customer.Status == CustomerStatus.Blocked)
        {
            throw new InvalidOperationException(
                "Заблокований клієнт не може оформлювати замовлення.");
        }

        if (customer.Status == CustomerStatus.Inactive)
        {
            throw new InvalidOperationException(
                "Неактивний клієнт не може оформлювати замовлення.");
        }

        var tier = customer.LoyaltyAccount?.Tier ?? LoyaltyTier.Bronze;
        var balance = customer.LoyaltyAccount?.PointsBalance ?? 0;

        var discount = await _discounts.ResolveAsync(customer, subtotal, cancellationToken);

        // Clamp instead of rejecting: the client may ask for more than the
        // customer can spend, and the applied count is returned so the UI can
        // explain the difference.
        var maxRedeemable = LoyaltyMath.MaxRedeemable(
            balance, subtotal, discount.Amount, _options.MaxRedeemPercent);

        var points = Math.Clamp(redeemPoints, 0, maxRedeemable);
        var pointsDiscount = points * LoyaltyMath.PointValue;
        var total = Math.Max(0m, subtotal - discount.Amount - pointsDiscount);

        return new OrderCustomerQuote(
            CustomerId: customer.Id,
            CustomerName: customer.Name,
            CustomerPhone: customer.Phone ?? string.Empty,
            LoyaltyTier: tier.ToString(),
            Subtotal: subtotal,
            DiscountRuleId: discount.RuleId,
            DiscountRuleName: discount.RuleName,
            DiscountPercent: discount.Percent,
            DiscountAmount: discount.Amount,
            PointsRedeemed: points,
            PointsDiscountAmount: pointsDiscount,
            TotalAmount: total,
            MaxRedeemablePoints: maxRedeemable);
    }
}
