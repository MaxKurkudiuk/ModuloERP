namespace ERP.Contracts.Inventory;

/// <summary>
/// Read contract over Inventory's warehouse/stock state — Stage 31 Крок 4.
/// Purchasing (reorder rules/suggestions, purchase-order validation) used to
/// inject <c>InventoryDbContext</c> directly; this interface is its only
/// Inventory access now (Context-Map forbidden link #1). The plan's alternative
/// — event-fed Purchasing-side projections — was weighed and deferred: these
/// are lookup-shaped reads whose consumers need the live quantities (reorder
/// suggestions) and exact existence answers (warehouse validation), which a
/// projection would only approximate until the next event.
/// <para>
/// The implementation is in-process (<c>ERP.Modules.Inventory.Services.
/// InventoryReader</c>) while the modular monolith shares one database;
/// Stage 32/34 swap the registration for an HTTP client. The contract itself
/// stays dependency-free (ADR 0004 §6).
/// </para>
/// </summary>
public interface IInventoryReader
{
    /// <summary>
    /// Batch warehouse lookup: returns a snapshot per known id — unknown ids
    /// are simply absent from the result, so callers use it both for display
    /// names and for existence validation.
    /// </summary>
    Task<IReadOnlyList<WarehouseSnapshot>> GetWarehousesAsync(
        IEnumerable<int> warehouseIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Current absolute stock quantities for the warehouses × items the caller
    /// is interested in (missing rows mean no stock row exists — consumers
    /// treat them as zero). Absolute values, never deltas: a redelivered read
    /// always re-states the same quantity.
    /// </summary>
    Task<IReadOnlyList<StockSnapshot>> GetStockAsync(
        IEnumerable<int> warehouseIds, IEnumerable<int> itemIds,
        CancellationToken cancellationToken = default);
}