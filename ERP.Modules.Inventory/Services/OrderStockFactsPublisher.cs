using ERP.Modules.Inventory.Data;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.Services;

/// <inheritdoc cref="IOrderStockFactsPublisher"/>
/// <remarks>
/// Stage 31 Крок 3. Reads run post-commit (the business transaction is closed),
/// so the published levels are the current truth. The movement lookup rides
/// the existing unique (Reference, ItemId) index; the deterministic References
/// are written by the in-transaction handlers ("ORDER-{orderId}" —
/// OrderCreatedEventHandler, "ORD-{orderId}" — StockReturnService).
/// </remarks>
public sealed class OrderStockFactsPublisher(
    InventoryDbContext db,
    IStockFactPublisher stockFacts) : IOrderStockFactsPublisher
{
    private readonly InventoryDbContext _db = db;
    private readonly IStockFactPublisher _stockFacts = stockFacts;

    public Task PublishOrderDeductionFactsAsync(
        int orderId,
        int warehouseId,
        IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken = default)
        => PublishAsync($"ORDER-{orderId}", warehouseId, itemIds, cancellationToken);

    public Task PublishCancellationFactsAsync(
        int orderId,
        int warehouseId,
        IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken = default)
        => PublishAsync($"ORD-{orderId}", warehouseId, itemIds, cancellationToken);

    private async Task PublishAsync(
        string movementReference,
        int warehouseId,
        IReadOnlyCollection<int> itemIds,
        CancellationToken cancellationToken)
    {
        // 1. The journal rows the in-transaction handler wrote for this order.
        var movements = await _db.StockMovements
            .AsNoTracking()
            .Where(m => m.Reference == movementReference)
            .ToListAsync(cancellationToken);

        foreach (var movement in movements)
        {
            await _stockFacts.PublishStockMovementRecordedAsync(movement, cancellationToken);
        }

        // 2. The absolute post-change level of every touched pair. A pair with
        //    no stock row has nothing to project (a phantom read row, if any,
        //    is reconcile's job).
        var distinctItemIds = itemIds.Distinct().ToList();
        if (distinctItemIds.Count == 0)
        {
            return;
        }

        var levels = await _db.Stocks
            .AsNoTracking()
            .Where(s => s.WarehouseId == warehouseId && distinctItemIds.Contains(s.ItemId))
            .Select(s => new { s.ItemId, s.Quantity })
            .ToDictionaryAsync(s => s.ItemId, s => s.Quantity, cancellationToken);

        foreach (var itemId in distinctItemIds)
        {
            if (levels.TryGetValue(itemId, out var quantity))
            {
                await _stockFacts.PublishStockLevelChangedAsync(
                    warehouseId, itemId, quantity, cancellationToken);
            }
        }
    }
}
