namespace ERP.Core.Contracts;

/// <summary>
/// Read-side customer lookup used by Sales to price an order without taking a
/// dependency on the CRM module (which would invert the module direction).
/// CRM implements this interface; Sales injects it from DI.
/// </summary>
public interface ICustomerDirectory
{
    /// <summary>
    /// Resolves the customer snapshot, the applicable discount and the points
    /// redemption for an order. Throws <see cref="KeyNotFoundException"/> when
    /// the customer does not exist and a domain error when it is inactive or
    /// blocked.
    /// </summary>
    Task<OrderCustomerQuote> GetForOrderAsync(
        int customerId,
        decimal subtotal,
        int redeemPoints,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Authoritative pricing for one order: everything Sales stores as a snapshot.
/// All amounts are in the order currency (UAH).
/// </summary>
public sealed record OrderCustomerQuote(
    int CustomerId,
    string CustomerName,
    string CustomerPhone,
    string LoyaltyTier,
    decimal Subtotal,
    int? DiscountRuleId,
    string? DiscountRuleName,
    decimal DiscountPercent,
    decimal DiscountAmount,
    int PointsRedeemed,
    decimal PointsDiscountAmount,
    decimal TotalAmount,
    int MaxRedeemablePoints = 0);
