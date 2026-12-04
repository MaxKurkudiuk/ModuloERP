using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 22, Step 6: POST /api/analytics/read-models/rebuild repopulates the
// analytics schema from core/inventory/sales. The shared container is polluted
// by other tests, so a full rebuild must reproduce *all* source rows (counts
// compared per projection) and the seeded rows are checked by id.
[Collection("integration")]
public class ReadModelRebuildTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task RebuildAll_RestoresEveryProjectionFromSource()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client, $"WH-rm-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(client, $"Товар {tag}");
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 7);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, -2);

        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");
        var orderId = await ReadModelTestSupport.CreateOrderAsync(
            client, warehouseId, customerId, itemId, 1);

        // Simulate a freshly migrated database: no read rows, no checkpoints.
        await ReadModelTestSupport.ResetAnalyticsAsync(_fixture);

        var response = await ReadModelTestSupport.PostAsync(
            client, "/api/analytics/read-models/rebuild");
        var rebuilt = response.GetProperty("projections").EnumerateArray()
            .Select(p => p.GetProperty("name").GetString())
            .ToArray();

        Assert.Equal(
            new[] { "Items", "Warehouses", "StockLevels", "StockMovements", "Orders" },
            rebuilt);

        using var scope = _fixture.Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var analytics = services.GetRequiredService<AnalyticsDbContext>();
        var core = services.GetRequiredService<CoreDbContext>();
        var inventory = services.GetRequiredService<InventoryDbContext>();
        var sales = services.GetRequiredService<SalesDbContext>();

        Assert.Equal(await core.Items.CountAsync(), await analytics.ItemReadModels.CountAsync());
        Assert.Equal(await inventory.Warehouses.CountAsync(), await analytics.WarehouseReadModels.CountAsync());
        Assert.Equal(await inventory.Stocks.CountAsync(), await analytics.StockLevelReadModels.CountAsync());
        Assert.Equal(await inventory.StockMovements.CountAsync(), await analytics.StockMovementReadModels.CountAsync());
        Assert.Equal(await sales.Orders.CountAsync(), await analytics.OrderReadModels.CountAsync());

        var checkpoints = await analytics.ProjectionCheckpoints.AsNoTracking().ToListAsync();
        Assert.Equal(5, checkpoints.Count);
        Assert.All(checkpoints, checkpoint =>
        {
            Assert.True(checkpoint.IsInitialized);
            Assert.NotNull(checkpoint.LastSuccessAt);
            Assert.Null(checkpoint.LastError);
        });

        // The seeded rows are back with the current names and quantities:
        // 7 - 2 received/written off, then the order deducted one more.
        var level = await analytics.StockLevelReadModels.AsNoTracking()
            .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        Assert.Equal(4, level.Quantity);
        Assert.Equal($"WH-rm-{tag}", level.WarehouseName);
        Assert.Equal($"Товар {tag}", level.ItemName);

        var order = await analytics.OrderReadModels.AsNoTracking()
            .SingleAsync(o => o.OrderId == orderId);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Equal(10m, order.TotalAmount);

        var movements = await analytics.StockMovementReadModels.AsNoTracking()
            .CountAsync(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId);
        Assert.Equal(3, movements);
    }

    [Fact]
    public async Task RebuildAll_Twice_IsIdempotent()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client);
        var itemId = await ReadModelTestSupport.CreateItemAsync(client);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 3);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, -1);

        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");
        var first = await CountAsync();

        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");
        var second = await CountAsync();

        Assert.Equal(first, second);

        // The unique keys are enforced by the schema, but assert explicitly that
        // the second rebuild did not append a duplicate line/movement.
        using var scope = _fixture.Factory.Services.CreateScope();
        var analytics = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        Assert.Equal(1, await analytics.StockLevelReadModels
            .CountAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId));
        Assert.Equal(2, await analytics.StockMovementReadModels
            .CountAsync(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId));
    }

    [Fact]
    public async Task RebuildSelected_RebuildsOnlyTheRequestedProjection()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client);
        var itemId = await ReadModelTestSupport.CreateItemAsync(client);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 5);

        // Corrupt two projections, then rebuild one of them.
        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            await db.ItemReadModels.Where(i => i.ItemId == itemId).ExecuteDeleteAsync();
            await db.StockLevelReadModels
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .ExecuteDeleteAsync();
        });

        var response = await ReadModelTestSupport.PostJsonAsync(
            client,
            "/api/analytics/read-models/rebuild",
            new { projections = new[] { "items" } });

        var rebuilt = response.GetProperty("projections").EnumerateArray().ToList();
        Assert.Single(rebuilt);
        Assert.Equal("Items", rebuilt[0].GetProperty("name").GetString());

        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            Assert.NotNull(await db.ItemReadModels.AsNoTracking()
                .FirstOrDefaultAsync(i => i.ItemId == itemId));
            Assert.Null(await db.StockLevelReadModels.AsNoTracking()
                .FirstOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId));
        });

        // Leave the shared read side consistent for the next test class.
        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");
    }

    [Fact]
    public async Task Rebuild_UnknownProjection_Returns400()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var response = await client.PostAsJsonAsync(
            "/api/analytics/read-models/rebuild",
            new { projections = new[] { "Nope" } });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<(int Items, int Warehouses, int Levels, int Movements, int Orders)>
        CountAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        return (
            await db.ItemReadModels.CountAsync(),
            await db.WarehouseReadModels.CountAsync(),
            await db.StockLevelReadModels.CountAsync(),
            await db.StockMovementReadModels.CountAsync(),
            await db.OrderReadModels.CountAsync());
    }
}
