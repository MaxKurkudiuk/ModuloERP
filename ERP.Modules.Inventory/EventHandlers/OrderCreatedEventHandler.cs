using ERP.Core.Events;
using ERP.Core.Exceptions;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Decrements stock when Sales publishes <see cref="OrderCreatedEvent"/>.
/// Throwing <see cref="InsufficientStockException"/> aborts the sale: SalesService publishes
/// inside its transaction, so the order rolls back together with the stock change (Stage 10).
/// Each sold line also leaves an Outbound row in the movements journal (Stage 15.2),
/// attributed to the order since the event carries no username.
/// </summary>
public class OrderCreatedEventHandler(InventoryDbContext inventoryContext)
    : INotificationHandler<OrderCreatedEvent>
{
    private readonly InventoryDbContext _inventoryContext = inventoryContext;

    public async Task Handle(OrderCreatedEvent notification, CancellationToken cancellationToken)
    {
        foreach (var item in notification.Items)
        {
            // 1. Шукаємо товар на конкретному складі
            var stock = await _inventoryContext.Stocks
                .FirstOrDefaultAsync(
                    s => s.WarehouseId == notification.WarehouseId && s.ItemId == item.ItemId,
                    cancellationToken);

            // 2. Перевіряємо наявність
            var available = stock?.Quantity ?? 0;
            if (stock == null || stock.Quantity < item.Quantity)
            {
                // Доменний виняток → API поверне 409 Conflict, а транзакція в Sales зробить Rollback.
                throw new InsufficientStockException(
                    notification.WarehouseId, item.ItemId, item.Quantity, available);
            }

            // 3. Зменшуємо залишок
            stock.Quantity -= item.Quantity;

            // 4. Журнал (Stage 15.2): той же SaveChanges — сток і лог компустяться разом.
            _inventoryContext.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = notification.WarehouseId,
                TargetWarehouseId = null,
                ItemId = item.ItemId,
                Type = StockMovementType.Outbound,
                Quantity = item.Quantity,
                CreatedBy = $"Замовлення #{notification.OrderId}",
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _inventoryContext.SaveChangesAsync(cancellationToken);
    }
}
