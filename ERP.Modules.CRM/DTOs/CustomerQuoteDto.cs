namespace ERP.Modules.CRM.DTOs;

/// <summary>
/// Live pricing preview for the Sales order form (Stage 21, Step 4). Mirrors
/// <see cref="ERP.Core.Contracts.OrderCustomerQuote"/> plus the tier name and the
/// cap on redeemable points, so the UI can label the discount and clamp the input.
/// </summary>
public class CustomerQuoteDto
{
    public int CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;

    /// <summary>Stable tier key (<c>Bronze</c>/<c>Silver</c>/<c>Gold</c>/<c>Platinum</c>).</summary>
    public string LoyaltyTier { get; set; } = string.Empty;
    public string LoyaltyTierName { get; set; } = string.Empty;

    public decimal Subtotal { get; set; }

    public int? DiscountRuleId { get; set; }
    public string? DiscountRuleName { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }

    public int PointsRedeemed { get; set; }
    public decimal PointsDiscountAmount { get; set; }

    /// <summary>Upper bound for the points input: balance, 20 % cap and remainder.</summary>
    public int MaxRedeemablePoints { get; set; }

    public decimal TotalAmount { get; set; }
}
