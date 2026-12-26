using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Sales;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Analytics.Consumers;
using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

// Stage 31 Крок 3: the read models own their order-status enum mirror; the
// event/status strings are parsed against it (Sales imports stay for the
// seeded catalog rows only).
using AnalyticsOrderStatus = ERP.Modules.Analytics.Entities.OrderStatus;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 5: the Analytics integration consumers (read-model
/// projections) against the shared container. Since Stage 31 Крок 3 the
/// consumers are payload-driven: every fact travels inside the contract
/// (normalized by <see cref="ContractProjectionMapper"/> onto the
/// <see cref="IReadModelProjector"/> payload records) - the projector reads
/// nothing but the analytics context, so a consumer never touches a source
/// schema. Insufficient facts (a null quantity, an unknown status/type
/// string) are logged and skipped, never projected (ADR 0004 §4). Replays go
/// through the same payload projector, so a redelivered fact re-upserts the
/// same keyed row.
/// </summary>
[Collection("integration")]
public class AnalyticsConsumerTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids: the consumers project without FKs or source reads, so
    // the high range never collides with real data in the shared container.
    private static int _itemIdCounter = 705_000_000;
    private static int _orderIdCounter = 706_000_000;
    private static int _movementIdCounter = 707_000_000;

    private void RegisterAnalyticsServices(IServiceCollection s)
    {
        // Stage 31 Крок 3: the payload-driven consumers need nothing but the
        // analytics projection stack - no source DbContexts.
        s.AddDbContext<AnalyticsDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
        s.AddSingleton<MovementProjectionGate>();
        s.AddOptions<AnalyticsOptions>();
        s.AddScoped<IReadModelProjector, ReadModelProjector>();
    }

    [Fact]
    public async Task ItemChanged_ConsumerProjectsThePayloadNotTheCatalog()
    {
        // A catalog row exists with different values: the consumer must
        // project the event payload, never re-read the catalog.
        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"T-{Guid.NewGuid():N}",
                Name = "Тестовий товар",
                BasePrice = 123.45m,
            };
            db.Items.Add(item);
            await db.SaveChangesAsync();
            itemId = item.Id;
        }

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsItemChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new ItemChangedIntegrationEvent
        {
            ItemId = itemId,
            Code = "SKU-PAYLOAD",
            Name = "Назва з події",
            BasePrice = 77.7m,
        });
        Assert.True(await harness.Consumed.Any<ItemChangedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var row = await db.ItemReadModels.AsNoTracking().SingleAsync(r => r.ItemId == itemId);
            Assert.Equal("SKU-PAYLOAD", row.Code);
            Assert.Equal("Назва з події", row.Name);
            Assert.Equal(77.7m, row.BasePrice);
        }
    }

    [Fact]
    public async Task WarehouseChanged_Deleted_RemovesReadRow()
    {
        int warehouseId;
        string warehouseName;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var warehouse = new Warehouse { Name = $"Склад {Guid.NewGuid():N}", Location = "Тест" };
            db.Warehouses.Add(warehouse);
            await db.SaveChangesAsync();
            warehouseId = warehouse.Id;
            warehouseName = warehouse.Name;
        }

        // Deterministic baseline: project the warehouse before the event.
        // The projector is payload-driven, so the baseline carries the fact.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();
            await projector.ProjectWarehouseAsync(
                new WarehouseProjectionData(warehouseId, warehouseName, "Тест", Deleted: false));
        }

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsWarehouseChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new WarehouseChangedIntegrationEvent
        {
            WarehouseId = warehouseId,
            ChangeType = WarehouseChangeType.Deleted,
        });
        Assert.True(await harness.Consumed.Any<WarehouseChangedIntegrationEvent>());

        using (var checkScope = _fixture.Factory.Services.CreateScope())
        {
            var db = checkScope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var count = await db.WarehouseReadModels.AsNoTracking().CountAsync(r => r.WarehouseId == warehouseId);
            Assert.Equal(0, count);
        }
    }

    [Fact]
    public async Task StockLevelChanged_ProjectsPayloadQuantity_UpsertsByKey()
    {
        var warehouseId = Interlocked.Increment(ref _itemIdCounter);
        var itemId = Interlocked.Increment(ref _itemIdCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsStockLevelChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();

        // The absolute post-change quantity travels with the fact.
        await harness.Bus.Publish(new StockLevelChangedIntegrationEvent
        {
            WarehouseId = warehouseId,
            ItemId = itemId,
            Quantity = 42,
        });
        Assert.True(await harness.Consumed.Any<StockLevelChangedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var row = await db.StockLevelReadModels.AsNoTracking()
                .SingleAsync(r => r.WarehouseId == warehouseId && r.ItemId == itemId);
            Assert.Equal(42, row.Quantity);
        }

        // A later fact for the same key upserts the same row - the old
        // absolute value is replaced, never duplicated.
        await harness.Bus.Publish(new StockLevelChangedIntegrationEvent
        {
            WarehouseId = warehouseId,
            ItemId = itemId,
            Quantity = 99,
        });

        // The in-memory transport delivers asynchronously (the first fact's
        // Consumed.Any gate above), so under shared-container load the second
        // projection can lag the read: wait for the fact to be applied - the
        // same WaitUntilAsync pattern the finance redelivery test uses -
        // before asserting, never a fixed sleep.
        await MessagingTestSupport.WaitUntilAsync(
            async () =>
            {
                using var scope = _fixture.Factory.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
                var rows = await db.StockLevelReadModels.AsNoTracking()
                    .Where(r => r.WarehouseId == warehouseId && r.ItemId == itemId)
                    .ToListAsync();
                return rows.Count == 1 && rows[0].Quantity == 99;
            },
            TimeSpan.FromSeconds(10),
            $"Stock level ({warehouseId}, {itemId}) never reached 99 after the second fact.");

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var rows = await db.StockLevelReadModels.AsNoTracking()
                .Where(r => r.WarehouseId == warehouseId && r.ItemId == itemId)
                .ToListAsync();
            var row = Assert.Single(rows);
            Assert.Equal(99, row.Quantity);
        }
    }

    [Fact]
    public async Task StockLevelChanged_NullQuantity_IsSkipped()
    {
        // A pre-Крок-3 journal row carries no quantity: the consumer must
        // skip the projection (no row, no throw) instead of inventing a level.
        var warehouseId = Interlocked.Increment(ref _itemIdCounter);
        var itemId = Interlocked.Increment(ref _itemIdCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsStockLevelChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new StockLevelChangedIntegrationEvent
        {
            WarehouseId = warehouseId,
            ItemId = itemId,
            // Quantity intentionally null.
        });
        Assert.True(await harness.Consumed.Any<StockLevelChangedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var count = await db.StockLevelReadModels.AsNoTracking()
                .CountAsync(r => r.WarehouseId == warehouseId && r.ItemId == itemId);
            Assert.Equal(0, count);
        }
    }

    [Fact]
    public async Task StockMovementRecorded_ConsumerProjectsMovement()
    {
        var itemId = Interlocked.Increment(ref _itemIdCounter);
        var sourceWarehouseId = Interlocked.Increment(ref _itemIdCounter);
        var targetWarehouseId = Interlocked.Increment(ref _itemIdCounter);
        var movementId = Interlocked.Increment(ref _movementIdCounter);
        var factMoment = new DateTime(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);

        // Names resolve from the analytics read models: project the fact
        // snapshots first, then the movement.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();
            await projector.ProjectItemAsync(
                new ItemProjectionData(itemId, $"SKU-MV-{movementId}", $"Товар {movementId}", 1m));
            await projector.ProjectWarehouseAsync(
                new WarehouseProjectionData(sourceWarehouseId, $"WH-mv-{movementId}", "Львів", Deleted: false));
            await projector.ProjectWarehouseAsync(
                new WarehouseProjectionData(targetWarehouseId, $"WH-mv-{movementId}-B", "Одеса", Deleted: false));
        }

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsStockMovementRecordedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new StockMovementRecordedIntegrationEvent
        {
            MovementId = movementId,
            SourceWarehouseId = sourceWarehouseId,
            TargetWarehouseId = targetWarehouseId,
            ItemId = itemId,
            Type = nameof(ERP.Modules.Inventory.Entities.StockMovementType.Transfer),
            Quantity = 3,
            CreatedBy = "Тестовий склад",
            Reference = $"REF-{movementId}",
            OccurredAt = factMoment,
        });
        Assert.True(await harness.Consumed.Any<StockMovementRecordedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var row = await db.StockMovementReadModels.AsNoTracking()
                .SingleAsync(m => m.MovementId == movementId);

            Assert.Equal(
                ERP.Modules.Analytics.Entities.StockMovementType.Transfer, row.Type);
            Assert.Equal(3, row.Quantity);
            Assert.Equal("Тестовий склад", row.CreatedBy);
            Assert.Equal(factMoment, row.CreatedAt);
            Assert.Equal($"SKU-MV-{movementId}", row.ItemCode);
            Assert.Equal($"Товар {movementId}", row.ItemName);
            Assert.Equal($"WH-mv-{movementId}", row.SourceWarehouseName);
            Assert.Equal($"WH-mv-{movementId}-B", row.TargetWarehouseName);
            Assert.Equal($"REF-{movementId}", row.Reference);
        }
    }

    [Fact]
    public async Task StockMovementRecorded_UnknownType_IsSkipped()
    {
        // ADR 0004 §4: an unknown Type string (name OR numeric - the mapper
        // requires an exact member-name match) is logged and skipped: no row,
        // no throw.
        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsStockMovementRecordedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();

        var unknownId = Interlocked.Increment(ref _movementIdCounter);
        var numericId = Interlocked.Increment(ref _movementIdCounter);

        await harness.Bus.Publish(new StockMovementRecordedIntegrationEvent
        {
            MovementId = unknownId,
            SourceWarehouseId = 1,
            ItemId = 1,
            Type = "Teleport",
            Quantity = 1,
        });
        await harness.Bus.Publish(new StockMovementRecordedIntegrationEvent
        {
            MovementId = numericId,
            SourceWarehouseId = 1,
            ItemId = 1,
            // Enum.TryParse would accept "9"; the mapper must reject it.
            Type = "9",
            Quantity = 1,
        });
        Assert.True(await harness.Consumed.Any<StockMovementRecordedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var count = await db.StockMovementReadModels.AsNoTracking()
                .CountAsync(m => m.MovementId == unknownId || m.MovementId == numericId);
            Assert.Equal(0, count);
        }
    }

    [Fact]
    public async Task OrderCommitted_ConsumerProjectsOrderReadModel()
    {
        var orderId = Interlocked.Increment(ref _orderIdCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsOrderCommittedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderCommittedIntegrationEvent
        {
            OrderId = orderId,
            UserId = 7,
            WarehouseId = 3,
            CustomerId = 42,
            CustomerName = "Іван",
            CustomerPhone = "+380000000000",
            TotalAmount = 250m,
            Items =
            [
                new OrderLineSnapshot { ItemId = 1, Quantity = 1, UnitPrice = 200m },
                new OrderLineSnapshot { ItemId = 2, Quantity = 2, UnitPrice = 25m },
            ],
        });
        Assert.True(await harness.Consumed.Any<OrderCommittedIntegrationEvent>());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var row = await db.OrderReadModels.AsNoTracking().SingleAsync(r => r.OrderId == orderId);

        // A committed order is always created Pending (Sales state machine),
        // so the payload carries no status.
        Assert.Equal(AnalyticsOrderStatus.Pending, row.Status);
        Assert.Equal(7, row.UserId);
        Assert.Equal(42, row.CustomerId);
        Assert.Equal("Іван", row.CustomerName);
        Assert.Equal("+380000000000", row.CustomerPhone);
        Assert.Equal(3, row.WarehouseId);
        Assert.Equal(250m, row.TotalAmount);
        Assert.Equal(2, row.ItemsCount);
    }

    [Fact]
    public async Task OrderStatusChanged_Cancelled_ProjectsCancelledStatus()
    {
        // The status fact is a status-only update: the row must already exist
        // (OrderCommitted projects it first).
        var orderId = Interlocked.Increment(ref _orderIdCounter);
        await ProjectOrderRowAsync(orderId, AnalyticsOrderStatus.Pending);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsOrderStatusChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            OldStatus = "Paid",
            NewStatus = "Cancelled",
        });
        Assert.True(await harness.Consumed.Any<OrderStatusChangedIntegrationEvent>());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var row = await db.OrderReadModels.AsNoTracking().SingleAsync(r => r.OrderId == orderId);
        Assert.Equal(AnalyticsOrderStatus.Cancelled, row.Status);
    }

    [Fact]
    public async Task OrderStatusChanged_UnknownStatus_IsSkipped()
    {
        // An unknown NewStatus string (name OR numeric) is logged and
        // skipped: the row keeps its previous status (ADR 0004 §4).
        var orderId = Interlocked.Increment(ref _orderIdCounter);
        await ProjectOrderRowAsync(orderId, AnalyticsOrderStatus.Pending);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsOrderStatusChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            OldStatus = "Pending",
            NewStatus = "Teleported",
        });
        Assert.True(await harness.Consumed.Any<OrderStatusChangedIntegrationEvent>());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var row = await db.OrderReadModels.AsNoTracking().SingleAsync(r => r.OrderId == orderId);
        Assert.Equal(AnalyticsOrderStatus.Pending, row.Status);
    }

    [Fact]
    public async Task OrderCancelled_ConsumerMarksRowCancelled()
    {
        // The cancellation fact is status-only since Крок 3: the stock
        // restoration travels through the Inventory fact cascade.
        var orderId = Interlocked.Increment(ref _orderIdCounter);
        await ProjectOrderRowAsync(orderId, AnalyticsOrderStatus.Paid);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsOrderCancelledConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderCancelledIntegrationEvent
        {
            OrderId = orderId,
            WarehouseId = 3,
            WasPaid = true,
            TotalAmount = 250m,
            Items = [new OrderLineSnapshot { ItemId = 1, Quantity = 2 }],
        });
        Assert.True(await harness.Consumed.Any<OrderCancelledIntegrationEvent>());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var row = await db.OrderReadModels.AsNoTracking().SingleAsync(r => r.OrderId == orderId);
        Assert.Equal(AnalyticsOrderStatus.Cancelled, row.Status);
    }

    /// <summary>
    /// Pre-projects an order read row through the shared host's projector -
    /// the same payload shape the OrderCommitted consumer applies.
    /// </summary>
    private async Task ProjectOrderRowAsync(int orderId, AnalyticsOrderStatus status)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();
        await projector.ProjectOrderAsync(new OrderProjectionData(
            orderId,
            UserId: 7,
            CustomerId: 42,
            CustomerName: "Іван",
            CustomerPhone: "+380000000000",
            Status: status,
            WarehouseId: 3,
            TotalAmount: 250m,
            ItemsCount: 1,
            CreatedAt: DateTime.UtcNow));
    }
}