using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Creates the CRM projection of a sales order (Stage 21, Step 5). <c>OrderId</c>
/// is unique, which is what makes event handling idempotent: a repeated
/// committed/status event finds the row and does not create a second one.
/// </summary>
public class CustomerOrderProjection(CrmDbContext crmDb) : ICustomerOrderProjection
{
    private readonly CrmDbContext _crmDb = crmDb;

    public async Task<CustomerOrder> EnsureAsync(
        int orderId,
        int customerId,
        decimal totalAmount,
        int pointsRedeemed,
        DateTime orderedAt,
        CancellationToken cancellationToken = default)
    {
        var existing = await _crmDb.CustomerOrders
            .FirstOrDefaultAsync(o => o.OrderId == orderId, cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        var now = DateTime.UtcNow;
        var projection = new CustomerOrder
        {
            OrderId = orderId,
            CustomerId = customerId,
            TotalAmount = totalAmount,
            Status = OrderStatus.Pending,
            OrderedAt = EnsureUtc(orderedAt),
            PointsRedeemed = pointsRedeemed,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _crmDb.CustomerOrders.Add(projection);
        await _crmDb.SaveChangesAsync(cancellationToken);

        return projection;
    }

    // The event timestamps are UTC, but a default(DateTime) from a partially
    // populated event must still be storable in a timestamptz column.
    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value == default ? DateTime.UtcNow : value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value == default ? DateTime.UtcNow : value, DateTimeKind.Utc),
    };
}
