using ERP.Core.Events;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Returns stock when Sales cancels an order (compensation for OrderCreatedEvent).
/// Missing stock rows are recreated (a cancelled sale must not depend on rows
/// deleted meanwhile); a missing warehouse aborts the cancellation instead
/// (KeyNotFound → 404, and the Sales transaction rolls the status back).
/// Each returned line leaves an Inbound row in the movements journal (Stage 15.2),
/// attributed to the order since the event carries no username.
/// </summary>
public class OrderCancelledEventHandler(InventoryDbContext inventoryContext)
    : INotificationHandler<OrderCancelledEvent>
{
    private readonly InventoryDbContext _inventoryContext = inventoryContext;

    public async Task Handle(OrderCancelledEvent notification, CancellationToken cancellationToken)
    {
        var warehouseExists = await _inventoryContext.Warehouses
            .AnyAsync(w => w.Id == notification.WarehouseId, cancellationToken);
        if (!warehouseExists)
        {
            throw new KeyNotFoundException($"Склад з Id={notification.WarehouseId} не знайдено.");
        }

        foreach (var item in notification.Items)
        {
            var stock = await _inventoryContext.Stocks
                .FirstOrDefaultAsync(
                    s => s.WarehouseId == notification.WarehouseId && s.ItemId == item.ItemId,
                    cancellationToken);

            if (stock is null)
            {
                _inventoryContext.Stocks.Add(new Stock
                {
                    WarehouseId = notification.WarehouseId,
                    ItemId = item.ItemId,
                    Quantity = item.Quantity,
                    UpdatedAt = DateTime.UtcNow,
                });
            }
            else
            {
                stock.Quantity += item.Quantity;
                stock.UpdatedAt = DateTime.UtcNow;
            }

            // Журнал (Stage 15.2): той же SaveChanges — повернення і лог компустяться разом.
            _inventoryContext.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = notification.WarehouseId,
                TargetWarehouseId = null,
                ItemId = item.ItemId,
                Type = StockMovementType.Inbound,
                Quantity = item.Quantity,
                CreatedBy = $"Замовлення #{notification.OrderId}",
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _inventoryContext.SaveChangesAsync(cancellationToken);
    }
}
