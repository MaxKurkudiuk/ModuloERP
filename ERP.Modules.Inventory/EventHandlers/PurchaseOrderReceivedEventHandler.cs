using ERP.Core.Events;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Inventory.EventHandlers;

/// <summary>
/// Posts inbound stock when Purchasing publishes
/// <see cref="PurchaseOrderReceivedEvent"/> (Stage 20.4).
/// Idempotent per document: a movement with Reference "PO-{id}" means the
/// receipt was already posted, so a repeated event (or /repost) is a no-op.
/// All lines share one SaveChanges: either the whole document posts or none.
/// </summary>
public class PurchaseOrderReceivedEventHandler(InventoryDbContext inventoryContext)
    : INotificationHandler<PurchaseOrderReceivedEvent>
{
    private readonly InventoryDbContext _inventoryContext = inventoryContext;

    public async Task Handle(PurchaseOrderReceivedEvent notification, CancellationToken cancellationToken)
    {
        var reference = $"PO-{notification.PurchaseOrderId}";

        var alreadyPosted = await _inventoryContext.StockMovements
            .AnyAsync(m => m.Reference == reference, cancellationToken);
        if (alreadyPosted)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var createdBy = string.IsNullOrWhiteSpace(notification.ReceivedBy)
            ? "system"
            : notification.ReceivedBy.Trim();

        foreach (var item in notification.Items)
        {
            var stock = await _inventoryContext.Stocks
                .FirstOrDefaultAsync(
                    s => s.WarehouseId == notification.WarehouseId && s.ItemId == item.ItemId,
                    cancellationToken);

            if (stock is null)
            {
                stock = new Stock
                {
                    WarehouseId = notification.WarehouseId,
                    ItemId = item.ItemId,
                    Quantity = item.Quantity,
                    UpdatedAt = now,
                };
                _inventoryContext.Stocks.Add(stock);
            }
            else
            {
                stock.Quantity += item.Quantity;
                stock.UpdatedAt = now;
            }

            _inventoryContext.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = notification.WarehouseId,
                TargetWarehouseId = null,
                ItemId = item.ItemId,
                Type = StockMovementType.Inbound,
                Quantity = item.Quantity,
                Reference = reference,
                CreatedBy = createdBy,
                CreatedAt = now,
            });
        }

        // One SaveChanges = one transaction: stock and journal commit together.
        await _inventoryContext.SaveChangesAsync(cancellationToken);
    }
}
