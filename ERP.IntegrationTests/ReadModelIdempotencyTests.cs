using ERP.Core.Events;
using ERP.Modules.Analytics;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Inventory.Data;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 22, Step 6: replayed events, a re-run journal drain and a repeated
// rebuild must never append duplicate read rows. Keys are the source ids:
// MovementId, (WarehouseId, ItemId) and OrderId.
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

        var notification = new StockLevelChangedEvent
        {
            WarehouseId = warehouseId,
            ItemId = itemId,
            OccurredAt = DateTime.UtcNow,
        };

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
            // The projector re-reads the absolute quantity from inventory, so a
            // replayed event is a no-op for the numbers and the row keys.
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

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();

            await projector.ProjectStockLevelAsync(warehouseId, itemId);
            await projector.ProjectStockLevelAsync(warehouseId, itemId);

            await projector.ProjectPendingMovementsAsync();
            await projector.ProjectPendingMovementsAsync();
        }

        var sourceMaxMovementId = await ReadModelTestSupport.WithInventoryAsync(_fixture, async db =>
            await db.StockMovements
                .Where(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId)
                .MaxAsync(m => m.Id));

        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            var levels = await db.StockLevelReadModels.AsNoTracking()
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .ToListAsync();
            Assert.Single(levels);
            Assert.Equal(3, levels[0].Quantity);

            var movements = await db.StockMovementReadModels.AsNoTracking()
                .Where(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId)
                .ToListAsync();
            Assert.Equal(2, movements.Count);
            Assert.Equal(2, movements.Select(m => m.MovementId).Distinct().Count());
            Assert.Contains(movements, m => m.MovementId == sourceMaxMovementId);

            var checkpoint = await db.ProjectionCheckpoints.AsNoTracking()
                .SingleAsync(c => c.Name == ProjectionNames.StockMovements);
            Assert.Equal(sourceMaxMovementId, checkpoint.LastSourceId);
        });
    }
}
