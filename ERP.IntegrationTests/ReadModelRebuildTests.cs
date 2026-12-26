using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Sales;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Services;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Projections;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 31 Крок 3: POST /api/analytics/read-models/rebuild replays the Stage
// 23 integration journal (core."OutboxMessages") instead of the source
// schemas. The shared container is polluted by other tests, so the seeded
// rows are checked by id (the journal replay is journal-scoped, never
// "count == source table"), plus one test seeds journal rows directly to pin
// the replay itself. Isolation rules still apply: unique tags, delta checks.
[Collection("integration")]
public class ReadModelRebuildTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids for the journal-seeding test: the read models carry no
    // FKs, so the high range never collides with real data.
    private static int _journalSeedIdCounter = 740_000_000;

    [Fact]
    public async Task RebuildAll_RestoresReadModelsFromJournal()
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
        var analytics = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();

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

    [Fact]
    public async Task Rebuild_ReplaysSeededJournalRows_IntoReadModels()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var itemId = Interlocked.Increment(ref _journalSeedIdCounter);
        var warehouseId = Interlocked.Increment(ref _journalSeedIdCounter);
        var orderId = Interlocked.Increment(ref _journalSeedIdCounter);
        var movementId = Interlocked.Increment(ref _journalSeedIdCounter);

        var itemCode = $"SKU-JR-{tag}";
        var itemName = $"Товар {tag}";
        var warehouseName = $"WH-jr-{tag}";
        var customerName = $"Клієнт {tag}";

        // Journal moments: the transition row deliberately sorts BEFORE the
        // commit row. The journal orders by (OccurredAt, Guid Id) and the Guid
        // is not monotonic, so the rebuild replays the commits in one pass and
        // the transitions in a second one - the final status is the transition
        // one even though the fact order in the journal is inverted.
        var moment = DateTime.UtcNow.AddMinutes(-1);
        var itemMoment = moment;
        var warehouseMoment = moment.AddSeconds(1);
        var levelMoment = moment.AddSeconds(2);
        var movementMoment = moment.AddSeconds(3);
        var transitionMoment = moment.AddSeconds(4);
        var commitMoment = moment.AddSeconds(5);

        var committed = new OrderCommittedIntegrationEvent
        {
            OrderId = orderId,
            UserId = 7,
            WarehouseId = warehouseId,
            CustomerId = 42,
            CustomerName = customerName,
            CustomerPhone = "+380000000000",
            TotalAmount = 5m,
            OccurredAt = commitMoment,
            Items =
            [
                new OrderLineSnapshot
                {
                    ItemId = itemId, Code = itemCode, Name = itemName, Quantity = 1, UnitPrice = 5m,
                },
            ],
        };
        var transitioned = new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            CustomerId = 42,
            OldStatus = "Pending",
            NewStatus = "Paid",
            TotalAmount = 5m,
            OccurredAt = transitionMoment,
        };

        var seedRows = new List<OutboxMessage>();
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();

            OutboxMessage Row<T>(T payload, DateTime occurredAt) => new()
            {
                // The journal filter matches the contract CLR full name.
                Type = typeof(T).FullName!,
                Payload = JsonSerializer.Serialize(payload, OutboxJson.Options),
                OccurredAt = occurredAt,
                // Processed: the HTTP drain must not redispatch the seeded
                // rows - the rebuild reads them through the journal contract.
                ProcessedAt = occurredAt,
            };

            seedRows.Add(Row(new ItemChangedIntegrationEvent
            {
                ItemId = itemId,
                Code = itemCode,
                Name = itemName,
                BasePrice = 5m,
                OccurredAt = itemMoment,
            }, itemMoment));

            seedRows.Add(Row(new WarehouseChangedIntegrationEvent
            {
                WarehouseId = warehouseId,
                Name = warehouseName,
                Location = "Тест",
                ChangeType = WarehouseChangeType.Created,
                OccurredAt = warehouseMoment,
            }, warehouseMoment));

            seedRows.Add(Row(new StockLevelChangedIntegrationEvent
            {
                WarehouseId = warehouseId,
                ItemId = itemId,
                Quantity = 5,
                OccurredAt = levelMoment,
            }, levelMoment));

            seedRows.Add(Row(new StockMovementRecordedIntegrationEvent
            {
                MovementId = movementId,
                SourceWarehouseId = warehouseId,
                TargetWarehouseId = null,
                ItemId = itemId,
                Type = "Inbound",
                Quantity = 5,
                CreatedBy = "Тестовий журнальний сід",
                Reference = $"JR-{tag}",
                OccurredAt = movementMoment,
            }, movementMoment));

            seedRows.Add(Row(committed, commitMoment));
            seedRows.Add(Row(transitioned, transitionMoment));

            db.OutboxMessages.AddRange(seedRows);
            await db.SaveChangesAsync();
        }

        try
        {
            var response = await ReadModelTestSupport.PostAsync(
                client, "/api/analytics/read-models/rebuild");

            var names = response.GetProperty("projections").EnumerateArray()
                .Select(p => p.GetProperty("name").GetString())
                .ToArray();
            Assert.Equal(
                new[] { "Items", "Warehouses", "StockLevels", "StockMovements", "Orders" },
                names);

            using var scope = _fixture.Factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();

            var item = await db.ItemReadModels.AsNoTracking()
                .SingleAsync(i => i.ItemId == itemId);
            Assert.Equal(itemCode, item.Code);
            Assert.Equal(itemName, item.Name);
            Assert.Equal(5m, item.BasePrice);

            var warehouse = await db.WarehouseReadModels.AsNoTracking()
                .SingleAsync(w => w.WarehouseId == warehouseId);
            Assert.Equal(warehouseName, warehouse.Name);

            var level = await db.StockLevelReadModels.AsNoTracking()
                .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
            Assert.Equal(5, level.Quantity);
            // Dependency order: the level names come from the projected
            // item/warehouse read models.
            Assert.Equal(itemName, level.ItemName);
            Assert.Equal(warehouseName, level.WarehouseName);

            var movement = await db.StockMovementReadModels.AsNoTracking()
                .SingleAsync(m => m.MovementId == movementId);
            Assert.Equal(StockMovementType.Inbound, movement.Type);
            Assert.Equal(5, movement.Quantity);
            Assert.Equal($"JR-{tag}", movement.Reference);

            var order = await db.OrderReadModels.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            // The commit projects Pending; the transition pass (second replay
            // pass) applies Paid - regardless of the journal row order.
            Assert.Equal(OrderStatus.Paid, order.Status);
            Assert.Equal(5m, order.TotalAmount);
            Assert.Equal(1, order.ItemsCount);
            Assert.Equal(customerName, order.CustomerName);
        }
        finally
        {
            // Leave the shared container clean: the seeded journal rows and
            // the read rows they produced. The entity initializer assigns the
            // Guid ids, so they are known before SaveChanges.
            var seedIds = seedRows.Select(r => r.Id).ToList();
            using var scope = _fixture.Factory.Services.CreateScope();
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            await core.OutboxMessages
                .Where(m => seedIds.Contains(m.Id))
                .ExecuteDeleteAsync();

            var analytics = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            await analytics.ItemReadModels
                .Where(i => i.ItemId == itemId).ExecuteDeleteAsync();
            await analytics.WarehouseReadModels
                .Where(w => w.WarehouseId == warehouseId).ExecuteDeleteAsync();
            await analytics.StockLevelReadModels
                .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId).ExecuteDeleteAsync();
            await analytics.StockMovementReadModels
                .Where(m => m.MovementId == movementId).ExecuteDeleteAsync();
            await analytics.OrderReadModels
                .Where(o => o.OrderId == orderId).ExecuteDeleteAsync();
        }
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