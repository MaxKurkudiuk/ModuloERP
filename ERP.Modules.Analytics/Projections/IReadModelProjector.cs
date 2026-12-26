namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Projects normalized facts into the <see cref="ERP.Modules.Analytics.Data.AnalyticsDbContext"/>
/// read models (Stage 22, Step 4). Since Stage 31 Крок 3 every fact arrives as
/// a <see cref="ProjectionData"/> record — a live event mapped by the handlers/
/// consumers or a journal row mapped by the replay — and the projector reads
/// nothing but the analytics context: denormalized names come from the
/// Analytics read models themselves, never from a source schema. Every
/// operation is idempotent — re-projecting the same key never creates
/// duplicate read rows.
/// </summary>
public interface IReadModelProjector
{
    /// <summary>
    /// Upserts the item read model from the catalog fact and refreshes the
    /// <c>ItemCode</c>/<c>ItemName</c> snapshots in the item's stock-level
    /// rows. Item deletion does not exist in the catalog yet.
    /// </summary>
    Task ProjectItemAsync(ItemProjectionData data);

    /// <summary>
    /// Upserts the warehouse read model from the catalog fact;
    /// <see cref="WarehouseProjectionData.Deleted"/> removes the read row and
    /// its stock-level rows (movements stay untouched).
    /// </summary>
    Task ProjectWarehouseAsync(WarehouseProjectionData data);

    /// <summary>
    /// Upserts one stock-level read row with the absolute post-change
    /// quantity; names are resolved from the Analytics item/warehouse read
    /// models. There is no delete variant: stock rows are never removed, and
    /// warehouse deletion is handled by <see cref="ProjectWarehouseAsync"/>.
    /// </summary>
    Task ProjectStockLevelAsync(StockLevelProjectionData data);

    /// <summary>
    /// Upserts the order read model from the OrderCommitted fact. The order's
    /// stock levels are refreshed separately by the StockLevelChanged facts
    /// (the Inventory post-commit cascade) — not here.
    /// </summary>
    Task ProjectOrderAsync(OrderProjectionData data);

    /// <summary>
    /// Applies an order-status fact (OrderStatusChanged / OrderCancelled) to
    /// the order read model. A missing row is a no-op: OrderCommitted always
    /// projects the row before any transition arrives.
    /// </summary>
    Task ProjectOrderStatusAsync(OrderStatusProjectionData data);

    /// <summary>
    /// Upserts one movement read row from the StockMovementRecorded fact,
    /// keyed by the source journal id (replay-idempotent). Names are resolved
    /// from the Analytics item/warehouse read models; the movement gate
    /// serializes concurrent upserts of the same id.
    /// </summary>
    Task ProjectMovementAsync(MovementProjectionData data, CancellationToken cancellationToken = default);
}
