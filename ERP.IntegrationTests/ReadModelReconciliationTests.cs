using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;

namespace ERP.IntegrationTests;

// Stage 22, Step 6: POST /api/analytics/read-models/reconcile compares every
// projection with its source and repairs missing/stale keys through the
// projectors. The source schemas must stay untouched.
[Collection("integration")]
public class ReadModelReconciliationTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Reconcile_RepairsDeletedAndTamperedRowsWithoutTouchingSources()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client, $"WH-rm-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(client, $"Товар {tag}");
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 6);

        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");
        var orderId = await ReadModelTestSupport.CreateOrderAsync(
            client, warehouseId, customerId, itemId, 1);

        // Consistent baseline first (a previous test class may have rebuilt).
        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");

        var sourceTotal = await ReadModelTestSupport.WithSalesAsync(_fixture, async db =>
            await db.Orders.AsNoTracking()
                .Where(o => o.Id == orderId)
                .Select(o => o.TotalAmount)
                .SingleAsync());

        // Corrupt: delete read rows and tamper with an order total.
        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            await db.ItemReadModels.Where(i => i.ItemId == itemId).ExecuteDeleteAsync();
            await db.WarehouseReadModels.Where(w => w.WarehouseId == warehouseId).ExecuteDeleteAsync();
            await db.StockLevelReadModels
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .ExecuteDeleteAsync();
            await db.StockMovementReadModels
                .Where(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId)
                .ExecuteDeleteAsync();

            var order = await db.OrderReadModels.SingleAsync(o => o.OrderId == orderId);
            order.TotalAmount += 100_000m;
            await db.SaveChangesAsync();
        });

        var result = await ReadModelTestSupport.PostAsync(
            client, "/api/analytics/read-models/reconcile");

        Assert.True(result.GetProperty("missing").GetInt32() >= 5,
            $"expected at least five keys to repair, got {result.GetProperty("missing")}");
        Assert.Equal(result.GetProperty("missing").GetInt32(), result.GetProperty("repaired").GetInt32());
        Assert.Empty(result.GetProperty("errors").EnumerateArray());

        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            Assert.NotNull(await db.ItemReadModels.AsNoTracking()
                .FirstOrDefaultAsync(i => i.ItemId == itemId));
            Assert.NotNull(await db.WarehouseReadModels.AsNoTracking()
                .FirstOrDefaultAsync(w => w.WarehouseId == warehouseId));

            var level = await db.StockLevelReadModels.AsNoTracking()
                .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
            Assert.Equal(5, level.Quantity);
            Assert.Equal($"Товар {tag}", level.ItemName);

            Assert.Equal(2, await db.StockMovementReadModels
                .CountAsync(m => m.ItemId == itemId && m.SourceWarehouseId == warehouseId));

            var order = await db.OrderReadModels.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(sourceTotal, order.TotalAmount);
        });

        // Sources are read-only for reconcile: the stock row and the order keep
        // their business values.
        var sourceQuantity = await ReadModelTestSupport.WithInventoryAsync(_fixture, async db =>
            await db.Stocks.AsNoTracking()
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
                .Select(s => s.Quantity)
                .SingleAsync());
        Assert.Equal(5, sourceQuantity);

        var sourceTotalAfter = await ReadModelTestSupport.WithSalesAsync(_fixture, async db =>
            await db.Orders.AsNoTracking()
                .Where(o => o.Id == orderId)
                .Select(o => o.TotalAmount)
                .SingleAsync());
        Assert.Equal(sourceTotal, sourceTotalAfter);

        // Reconcile repairs the rows; the checkpoints (initialized by the
        // rebuild) stay healthy.
        var status = await client.GetFromJsonAsync<JsonElement>("/api/analytics/read-models/status");
        Assert.All(status.GetProperty("projections").EnumerateArray(),
            projection => Assert.True(projection.GetProperty("isHealthy").GetBoolean()));
    }

    [Fact]
    public async Task Reconcile_OnConsistentReadSide_ReportsNoRepairs()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");

        var result = await ReadModelTestSupport.PostAsync(
            client, "/api/analytics/read-models/reconcile");

        Assert.Equal(0, result.GetProperty("missing").GetInt32());
        Assert.Equal(0, result.GetProperty("repaired").GetInt32());
        Assert.Empty(result.GetProperty("errors").EnumerateArray());

        Assert.All(result.GetProperty("projections").EnumerateArray(), projection =>
        {
            Assert.Equal(
                projection.GetProperty("sourceCount").GetInt32(),
                projection.GetProperty("readModelCount").GetInt32());
            Assert.Equal(
                projection.GetProperty("sourceSum").GetDecimal(),
                projection.GetProperty("readModelSum").GetDecimal());
        });
    }
}
