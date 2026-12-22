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
/// Each item leaves one Outbound row in the movements journal (Stage 15.2),
/// attributed to the order since the event carries no username.
/// <para>
/// Stage 31 Крок 3: duplicate lines are merged per item — the journal has a
/// unique (Reference, ItemId) index, and the Outbound rows now carry
/// Reference "ORDER-{orderId}" so the post-commit fact cascade
/// (OrderCommitted handler/consumer) can publish them to the Analytics
/// movements projection. The net deduction is unchanged.
/// </para>
/// </summary>
public class OrderCreatedEventHandler(InventoryDbContext inventoryContext)
    : INotificationHandler<OrderCreatedEvent>
{
    private readonly InventoryDbContext _inventoryContext = inventoryContext;

    public async Task Handle(OrderCreatedEvent notification, CancellationToken cancellationToken)
    {
        foreach (var group in notification.Items.GroupBy(i => i.ItemId))
        {
            var quantity = group.Sum(i => i.Quantity);

            // 1. Шукаємо товар на конкретному складі
            var stock = await _inventoryContext.Stocks
                .FirstOrDefaultAsync(
                    s => s.WarehouseId == notification.WarehouseId && s.ItemId == group.Key,
                    cancellationToken);

            // 2. Перевіряємо наявність
            var available = stock?.Quantity ?? 0;
            if (stock == null || stock.Quantity < quantity)
            {
                // Доменний виняток → API поверне 409 Conflict, а транзакція в Sales зробить Rollback.
                throw new InsufficientStockException(
                    notification.WarehouseId, group.Key, quantity, available);
            }

            // 3. Зменшуємо залишок
            stock.Quantity -= quantity;

            // 4. Журнал (Stage 15.2): той же SaveChanges — сток і лог компустяться разом.
            _inventoryContext.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = notification.WarehouseId,
                TargetWarehouseId = null,
                ItemId = group.Key,
                Type = StockMovementType.Outbound,
                Quantity = quantity,
                Reference = $"ORDER-{notification.OrderId}",
                CreatedBy = $"Замовлення #{notification.OrderId}",
                CreatedAt = DateTime.UtcNow,
            });
        }

        await _inventoryContext.SaveChangesAsync(cancellationToken);
    }
}
