using ERP.Core.Events;
using ERP.Core.Exceptions;
using ERP.Modules.Inventory.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Decrements stock when Sales publishes <see cref="OrderCreatedEvent"/>.
/// Throwing <see cref="InsufficientStockException"/> aborts the sale: SalesService publishes
/// inside its transaction, so the order rolls back together with the stock change (Stage 10).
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
        }

        await _inventoryContext.SaveChangesAsync(cancellationToken);
    }
}
