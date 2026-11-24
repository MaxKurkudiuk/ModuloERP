namespace ERP.Modules.CRM.Services;

/// <summary>
/// Pure loyalty arithmetic (Stage 21, Step 4), kept separate from the services
/// so the money rules can be read and tested in one place.
/// <para>
/// Points are worth 1 UAH each. Earning and redemption both use the order's
/// final <c>TotalAmount</c> (after discounts), so the ledger always matches the
/// amount the customer actually paid.
/// </para>
/// </summary>
public static class LoyaltyMath
{
    /// <summary>1 point = 1 UAH.</summary>
    public const decimal PointValue = 1m;

    /// <summary>
    /// Points earned for a paid order: one full 100 UAH of revenue per point
    /// (<c>CrmOptions.PointsPerHundred</c>). Fractions are dropped, never rounded up.
    /// </summary>
    public static int EarnedPoints(decimal totalAmount, int pointsPerHundred)
    {
        if (totalAmount <= 0 || pointsPerHundred <= 0)
        {
            return 0;
        }

        return (int)Math.Floor(totalAmount / 100m) * pointsPerHundred;
    }

    /// <summary>
    /// How many points the customer may actually spend on this order: never more
    /// than the balance, the configured share of the subtotal, or what is left
    /// after the discount.
    /// </summary>
    public static int MaxRedeemable(
        int balance,
        decimal subtotal,
        decimal discountAmount,
        decimal maxRedeemPercent)
    {
        if (balance <= 0 || subtotal <= 0)
        {
            return 0;
        }

        var remaining = subtotal - discountAmount;
        if (remaining <= 0)
        {
            return 0;
        }

        var percentCap = (int)Math.Floor(subtotal * maxRedeemPercent / 100m);
        var remainingCap = (int)Math.Floor(remaining);

        return Math.Clamp(Math.Min(balance, Math.Min(percentCap, remainingCap)), 0, int.MaxValue);
    }
}
