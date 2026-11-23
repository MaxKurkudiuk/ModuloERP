using ERP.Core.Contracts;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// CRM implementation of the read-side customer lookup used by Sales
/// (Stage 21, Step 3).
/// <para>
/// Step 3 only resolves the customer snapshot and enforces the status rule:
/// a blocked or inactive customer cannot place an order. Discounts and point
/// redemption are still priced at zero here - <c>DiscountService</c> and
/// <c>LoyaltyService</c> arrive in Step 4 and replace the body of this method.
/// </para>
/// </summary>
public class CustomerDirectory(CrmDbContext crmDb) : ICustomerDirectory
{
    private readonly CrmDbContext _crmDb = crmDb;

    public async Task<OrderCustomerQuote> GetForOrderAsync(
        int customerId,
        decimal subtotal,
        int redeemPoints,
        CancellationToken cancellationToken = default)
    {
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

        // Step 4: resolve the tier/discount rule here and redeem points through
        // LoyaltyService. Until then an order is priced at the plain subtotal.
        var tier = customer.LoyaltyAccount?.Tier ?? LoyaltyTier.Bronze;

        return new OrderCustomerQuote(
            CustomerId: customer.Id,
            CustomerName: customer.Name,
            CustomerPhone: customer.Phone ?? string.Empty,
            LoyaltyTier: tier.ToString(),
            Subtotal: subtotal,
            DiscountRuleId: null,
            DiscountRuleName: null,
            DiscountPercent: 0m,
            DiscountAmount: 0m,
            PointsRedeemed: 0,
            PointsDiscountAmount: 0m,
            TotalAmount: subtotal);
    }
}
