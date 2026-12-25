using ERP.Contracts.Sales;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Sales.Services;

/// <summary>
/// In-process <see cref="IOrderReader"/> over <c>sales."Orders"</c> (Stage 31
/// Крок 4). Thin on purpose: Delivery only needs the order's existence and the
/// customer name to prefill the shipment recipient. When Sales becomes a
/// separate service (Stage 32/34) the DI registration in <c>SalesExtension</c>
/// swaps this class for an HTTP client — consumer code never changes.
/// Registered scoped (the DbContext is scoped).
/// </summary>
public class SalesOrderReader(SalesDbContext salesDb) : IOrderReader
{
    public async Task<OrderSnapshot?> GetOrderSnapshotAsync(
        int orderId, CancellationToken cancellationToken = default) =>
        await salesDb.Orders
            .AsNoTracking()
            .Where(o => o.Id == orderId)
            .Select(o => new OrderSnapshot(o.Id, o.CustomerName))
            .FirstOrDefaultAsync(cancellationToken);
}