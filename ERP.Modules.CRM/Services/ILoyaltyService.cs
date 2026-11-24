using ERP.Modules.CRM.DTOs;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Loyalty ledger operations (Stage 21, Step 4). Step 4 ships the manual
/// <c>Adjust</c> path; the order-driven <c>Earn</c>/<c>Redeem</c>/<c>ReverseEarn</c>/
/// <c>RestoreRedeem</c> entries are added by the Step 5 event handlers through
/// the same ledger rules.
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
}
