namespace ERP.Contracts.Sales;

/// <summary>
/// Read contract over sales orders — Stage 31 Крок 4. Delivery used to inject
/// <c>ISalesService</c> directly (a synchronous cross-module call, Context-Map
/// forbidden link #3); this interface is its only order access now. The
/// implementation is in-process (<c>ERP.Modules.Sales.Services.SalesOrderReader</c>)
/// while the modular monolith shares one database; Stage 32/34 swap the
/// registration for an HTTP client when Sales becomes a separate service.
/// The contract itself stays dependency-free (ADR 0004 §6).
/// </summary>
public interface IOrderReader
{
    /// <summary>
    /// Returns the order snapshot or <c>null</c> when the order does not
    /// exist — the caller decides how to surface a miss (Delivery maps it to
    /// 404, exactly like the old <c>GetOrderAsync</c> call did).
    /// </summary>
    Task<OrderSnapshot?> GetOrderSnapshotAsync(
        int orderId, CancellationToken cancellationToken = default);
}