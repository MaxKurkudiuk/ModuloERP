using ERP.Contracts.Inventory;
using ERP.Core.Messaging;
using ERP.Modules.Inventory.Entities;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Inventory.Services;

/// <inheritdoc cref="IStockFactPublisher"/>
/// <remarks>
/// Stage 31 Крок 3. Call sites run after their business change committed
/// (decision D1); the try/catch + warning-log pattern matches the existing
/// warehouse/stock-level publishers — a failed journal write only delays the
/// read side (Admin outbox retry, reconcile, rebuild repair it).
/// </remarks>
public sealed class StockFactPublisher(
    IEventPublisher publisher,
    ILogger<StockFactPublisher> logger) : IStockFactPublisher
{
    private readonly IEventPublisher _publisher = publisher;
    private readonly ILogger<StockFactPublisher> _logger = logger;

    public async Task PublishStockLevelChangedAsync(
        int warehouseId,
        int itemId,
        int quantity,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _publisher.PublishAsync(new StockLevelChangedIntegrationEvent
            {
                WarehouseId = warehouseId,
                ItemId = itemId,
                Quantity = quantity,
                OccurredAt = DateTime.UtcNow,
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to publish StockLevelChangedIntegrationEvent for warehouse {WarehouseId}, item {ItemId}.",
                warehouseId,
                itemId);
        }
    }

    public async Task PublishStockMovementRecordedAsync(
        StockMovement movement,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await _publisher.PublishAsync(new StockMovementRecordedIntegrationEvent
            {
                MovementId = movement.Id,
                SourceWarehouseId = movement.SourceWarehouseId,
                TargetWarehouseId = movement.TargetWarehouseId,
                ItemId = movement.ItemId,
                // The Inventory enum must not leak across the boundary — the
                // same string rule the order-status events use.
                Type = movement.Type.ToString(),
                Quantity = movement.Quantity,
                CreatedBy = movement.CreatedBy,
                Reference = movement.Reference,
                OccurredAt = movement.CreatedAt,
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to publish StockMovementRecordedIntegrationEvent for movement {MovementId}.",
                movement.Id);
        }
    }
}
