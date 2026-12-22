using ERP.Core.Events;
using ERP.Modules.Analytics;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Inventory.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// Stage 31 Крок 3 mirror: the Analytics mirror of the Inventory movement
// type (identical values); the source rows carry the Inventory one.
using AnalyticsStockMovementType = ERP.Modules.Analytics.Entities.StockMovementType;

namespace ERP.IntegrationTests;

// Stage 22, Step 6: replayed events and repeated projections must never
// append duplicate read rows. Keys are the natural keys: (WarehouseId,
// ItemId), MovementId and OrderId. Since Stage 31 Крок 3 every projection is
// payload-driven: the fact carries the absolute value, so re-projecting the
// same payload upserts the same keyed row.
[Collection("integration")]
public class ReadModelIdempotencyTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task RepublishingStockEvent_DoesNotDuplicateRows()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client);
        var itemId = await ReadModelTestSupport.CreateItemAsync(client);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 5);

        // The absolute post-change quantity travels with the fact (the same
        // value the adjust published); a replayed event re-applies it.
        var notification = new StockLevelChangedEvent
        {
            WarehouseId = warehouseId,
            ItemId = itemId,
            Quantity = 5,
            OccurredAt = DateTime.UtcNow,
        };

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
            await publisher.Publish(notification);
            await publisher.Publish(notification);
        }

        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            var levels = await db.StockLevelReadModels.AsNoTracking()
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .ToListAsync();
            Assert.Single(levels);
            Assert.Equal(5, levels[0].Quantity);

            // The movements projection is fed exclusively by the movement
            // facts: a stock-level replay never appends a movement row.
            Assert.Equal(1, await db.StockMovementReadModels
                .CountAsync(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId));
        });
    }

    [Fact]
    public async Task ReprojectingMovementsAndStockLevel_IsIdempotent()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client);
        var itemId = await ReadModelTestSupport.CreateItemAsync(client);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 5);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, -2);

        // Read the source facts the payload projectors would receive: the
        // absolute level and the movements journal rows the facts mirror.
        var (sourceQuantity, sourceMovements) = await ReadModelTestSupport.WithInventoryAsync(_fixture, async db =>
        {
            var quantity = await db.Stocks.AsNoTracking()
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .Select(s => s.Quantity)
                .SingleAsync();

            var movements = await db.StockMovements.AsNoTracking()
                .Where(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId)
                .ToListAsync();

            return (quantity, movements);
        });

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();

            // Same payload, twice: the upsert key keeps a single row.
            await projector.ProjectStockLevelAsync(
                new StockLevelProjectionData(warehouseId, itemId, sourceQuantity));
            await projector.ProjectStockLevelAsync(
                new StockLevelProjectionData(warehouseId, itemId, sourceQuantity));

            foreach (var movement in sourceMovements)
            {
                var data = new MovementProjectionData(
                    movement.Id,
                    (AnalyticsStockMovementType)(int)movement.Type,
                    movement.Quantity,
                    movement.CreatedBy,
                    movement.CreatedAt,
                    movement.ItemId,
                    movement.SourceWarehouseId,
                    movement.TargetWarehouseId,
                    movement.Reference);

                await projector.ProjectMovementAsync(data);
                await projector.ProjectMovementAsync(data);
            }
        }

        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            var levels = await db.StockLevelReadModels.AsNoTracking()
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .ToListAsync();
            Assert.Single(levels);
            Assert.Equal(sourceQuantity, levels[0].Quantity);

            var movements = await db.StockMovementReadModels.AsNoTracking()
                .Where(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId)
                .ToListAsync();
            Assert.Equal(sourceMovements.Count, movements.Count);
            Assert.Equal(sourceMovements.Count, movements.Select(m => m.MovementId).Distinct().Count());
            Assert.Contains(movements, m => m.MovementId == sourceMovements.Max(m => m.Id));
        });
    }
}