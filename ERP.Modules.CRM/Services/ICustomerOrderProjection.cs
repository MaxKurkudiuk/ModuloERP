using ERP.Modules.CRM.Entities;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Ensures the CRM-side <see cref="CustomerOrder"/> projection exists for a
/// sales order (Stage 21, Step 5). Both event handlers call this, because the
/// committed and status-changed events can arrive in either order.
/// </summary>
public interface ICustomerOrderProjection
{
    /// <summary>
    /// Returns the projection for <paramref name="orderId"/>, creating it in
    /// <see cref="ERP.Modules.Sales.Entities.OrderStatus.Pending"/> when absent.
    /// An existing row is never overwritten (status/amount/points belong to the
    /// transition handlers), so replays are safe.
    /// </summary>
    Task<CustomerOrder> EnsureAsync(
        int orderId,
        int customerId,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime orderedAt,
        CancellationToken cancellationToken = default);
}
