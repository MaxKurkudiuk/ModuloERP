using ERP.Modules.CRM.DTOs;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Loyalty ledger operations (Stage 21). Step 4 ships the manual
/// <c>Adjust</c> path; Step 5 adds the order-driven entries written by the
/// post-commit event handlers. Every method is idempotent per
/// <c>(OrderId, Type)</c> so a replayed event cannot double-charge or double-pay.
/// </summary>
public interface ILoyaltyService
{
    /// <summary>
    /// Applies a signed manual adjustment (<c>Admin</c> only at the controller)
    /// and writes the matching ledger row in the same transaction. Throws
    /// <see cref="KeyNotFoundException"/> for an unknown customer and
    /// <see cref="InvalidOperationException"/> when a debit would overdraw.
    /// </summary>
    Task<LoyaltyAdjustmentDto> AdjustAsync(
        int customerId,
        int points,
        string reason,
        string actor);

    /// <summary>
    /// Reserves the points requested at checkout. Clamped to the current
    /// balance; returns the amount actually written to the ledger.
    /// </summary>
    Task<int> RedeemForOrderAsync(
        int customerId, int orderId, int requestedPoints,
        CancellationToken cancellationToken = default);

    /// <summary>Restores the points a cancelled order had reserved.</summary>
    Task<int> RestoreRedeemForOrderAsync(
        int customerId, int orderId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Awards points for a Paid/Shipped order. Returns how many were earned
    /// (0 for an order total below one full 100 UAH step).
    /// </summary>
    Task<int> EarnForOrderAsync(
        int customerId, int orderId, decimal totalAmount,
        CancellationToken cancellationToken = default);

    /// <summary>Reverses the points a cancelled order had earned.</summary>
    Task<int> ReverseEarnForOrderAsync(
        int customerId, int orderId, CancellationToken cancellationToken = default);
}
