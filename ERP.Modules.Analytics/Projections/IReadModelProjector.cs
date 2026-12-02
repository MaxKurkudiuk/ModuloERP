namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Projects source data (core/inventory/sales) into the
/// <see cref="ERP.Modules.Analytics.Data.AnalyticsDbContext"/> read models
/// (Stage 22, Step 4). Source reads are always <c>AsNoTracking</c>; upserts
/// are written into the analytics context. Every operation is idempotent —
/// re-projecting the same id never creates duplicate read rows.
/// </summary>
public interface IReadModelProjector
{
    /// <summary>
    /// Upserts the item read model and refreshes <c>ItemCode</c>/<c>ItemName</c>
    /// in the item's stock-level rows. When <paramref name="deleted"/> is true
    /// (or the item no longer exists in core) the read rows are removed.
    /// </summary>
    Task ProjectItemAsync(int itemId, bool deleted = false);

    /// <summary>
    /// Upserts the warehouse read model. When <paramref name="deleted"/> is true
    /// (or the warehouse no longer exists in inventory) the warehouse read row
    /// and its stock-level rows are removed; movements are left untouched.
    /// </summary>
    Task ProjectWarehouseAsync(int warehouseId, bool deleted = false);

    /// <summary>
    /// Upserts one stock-level read model row by <c>(WarehouseId, ItemId)</c>
    /// with the absolute quantity from <c>inventory.Stocks</c>. When there is
    /// no stock row for the pair the read row is removed.
    /// </summary>
    Task ProjectStockLevelAsync(int warehouseId, int itemId);

    /// <summary>
    /// Upserts the order read model from <c>sales.Orders</c> + <c>OrderItems</c>
    /// and refreshes the stock-level rows for the order's warehouse/items
    /// (the order's stock write was already committed).
    /// </summary>
    Task ProjectOrderAsync(int orderId);

    /// <summary>
    /// Upserts a single stock movement read row by its source id. Missing
    /// source rows remove the read row; used by reconciliation to repair the
    /// journal without replaying it from the first id.
    /// </summary>
    Task ProjectMovementAsync(int movementId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Drains pending stock movements (<c>Id</c> greater than the
    /// <c>StockMovements</c> checkpoint) into the movements read model in
    /// batches and advances the checkpoint to the max processed <c>Id</c>.
    /// </summary>
    Task ProjectPendingMovementsAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Full rebuild of the movements read model: deletes every read row,
    /// resets the journal checkpoint and drains the whole source journal.
    /// Serialized with <see cref="ProjectPendingMovementsAsync"/> by the
    /// movement gate.
    /// </summary>
    Task RebuildMovementsAsync(CancellationToken cancellationToken = default);
}
