using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 31 Крок 3: POST /api/analytics/read-models/reconcile compares every
// projection with the Stage 23 integration journal (read through
// IIntegrationEventJournal) and repairs missing/stale keys through the
// payload projectors. Source schemas are never read or written; read rows
// whose key has no journal fact are unverifiable and left alone. The shared
// container is polluted by other tests, so assertions are scoped to the
// test's own keys.
[Collection("integration")]
public class ReadModelReconciliationTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids for the unverifiable-row test: no journal fact will ever
    // exist for them in this run.
    private static int _unverifiableIdCounter = 750_000_000;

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

        // The test's own corrupted keys: item + warehouse + level + 2
        // movements + the stale order total.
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

        // Every read row a rebuild produced carries its journal fact, so the
        // verifiable sums agree. (journalCount and readModelCount legitimately
        // differ: the journal also holds superseded rows and deleted-warehouse
        // facts, which are not one read row each.)
        Assert.All(result.GetProperty("projections").EnumerateArray(), projection =>
        {
            Assert.Equal(
                projection.GetProperty("journalSum").GetDecimal(),
                projection.GetProperty("readModelSum").GetDecimal());
        });
    }

    [Fact]
    public async Task Reconcile_ReadRowWithoutJournalFact_IsLeftAlone()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        // Consistent baseline: after a rebuild every read row has its fact.
        await ReadModelTestSupport.PostAsync(client, "/api/analytics/read-models/rebuild");

        var itemId = Interlocked.Increment(ref _unverifiableIdCounter);
        var tamperedName = $"Неперевірюваний товар {itemId}";

        // A read row whose key has no journal fact at all (published before
        // the contract era, or outside the retention window): unverifiable,
        // so reconcile must neither repair nor count it as missing.
        await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
        {
            db.ItemReadModels.Add(new ItemReadModel
            {
                ItemId = itemId,
                Code = $"SKU-UNV-{itemId}",
                Name = tamperedName,
                BasePrice = 1m,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        });

        try
        {
            var result = await ReadModelTestSupport.PostAsync(
                client, "/api/analytics/read-models/reconcile");

            Assert.Equal(0, result.GetProperty("missing").GetInt32());
            Assert.Equal(0, result.GetProperty("repaired").GetInt32());
            Assert.Empty(result.GetProperty("errors").EnumerateArray());

            await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
            {
                var row = await db.ItemReadModels.AsNoTracking()
                    .SingleAsync(i => i.ItemId == itemId);
                Assert.Equal(tamperedName, row.Name);
                Assert.Equal(1m, row.BasePrice);
            });
        }
        finally
        {
            await ReadModelTestSupport.WithAnalyticsAsync(_fixture, async db =>
                await db.ItemReadModels
                    .Where(i => i.ItemId == itemId)
                    .ExecuteDeleteAsync());
        }
    }

    [Fact]
    public async Task Reconcile_WhileRebuildRuns_Returns409()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        // The reconcile runs share the rebuild gate: holding it simulates a
        // running rebuild and the endpoint must refuse with 409 instead of
        // queueing behind it.
        var gate = _fixture.Factory.Services.GetRequiredService<ReadModelRebuildGate>();
        Assert.True(gate.TryEnter());
        try
        {
            var response = await client.PostAsync(
                "/api/analytics/read-models/reconcile", null);

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        }
        finally
        {
            gate.Exit();
        }
    }
}