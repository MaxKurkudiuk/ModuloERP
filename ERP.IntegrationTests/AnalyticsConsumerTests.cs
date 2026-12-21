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
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 5: the Analytics integration consumers (read-model
/// projections) against the shared container. The consumers project directly
/// through IReadModelProjector (no in-process queue — the broker already
/// provides the async hop and the retry); replays go through the projector
/// itself, which re-reads the absolute source state, so a replayed event can
/// never resurrect an old quantity.
/// </summary>
[Collection("integration")]
public class AnalyticsConsumerTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private void RegisterAnalyticsServices(IServiceCollection s)
    {
        s.AddDbContext<CoreDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
        s.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
        s.AddDbContext<SalesDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
        s.AddDbContext<AnalyticsDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
        s.AddSingleton<MovementProjectionGate>();
        s.AddOptions<AnalyticsOptions>();
        s.AddScoped<IReadModelProjector, ReadModelProjector>();
    }

    [Fact]
    public async Task ItemChanged_ConsumerUpsertsReadModel()
    {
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
            Code = "ignored-by-the-projector",
            Name = "ignored-by-the-projector",
            BasePrice = 0m,
        });
        Assert.True(await harness.Consumed.Any<ItemChangedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var row = await db.ItemReadModels.AsNoTracking().SingleAsync(r => r.ItemId == itemId);
            // The projector re-reads the catalog, not the event payload.
            Assert.Equal("Тестовий товар", row.Name);
            Assert.Equal(123.45m, row.BasePrice);
        }
    }

    [Fact]
    public async Task WarehouseChanged_Deleted_RemovesReadRow()
    {
        int warehouseId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var warehouse = new Warehouse { Name = $"Склад {Guid.NewGuid():N}", Location = "Тест" };
            db.Warehouses.Add(warehouse);
            await db.SaveChangesAsync();
            warehouseId = warehouse.Id;
        }

        // Deterministic baseline: project the warehouse before the event.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();
            await projector.ProjectWarehouseAsync(warehouseId);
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
    public async Task StockLevelChanged_ProjectsAbsoluteQuantity_ReplayNeverResurrects()
    {
        int warehouseId;
        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var warehouse = new Warehouse { Name = $"Склад {Guid.NewGuid():N}", Location = "Тест" };
            db.Warehouses.Add(warehouse);
            await db.SaveChangesAsync();
            warehouseId = warehouse.Id;

            itemId = Interlocked.Increment(ref _itemIdCounter);
            db.Stocks.Add(new Stock { WarehouseId = warehouseId, ItemId = itemId, Quantity = 42 });
            await db.SaveChangesAsync();
        }

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsStockLevelChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new StockLevelChangedIntegrationEvent
        {
            WarehouseId = warehouseId,
            ItemId = itemId,
        });
        Assert.True(await harness.Consumed.Any<StockLevelChangedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var row = await db.StockLevelReadModels.AsNoTracking()
                .SingleAsync(r => r.WarehouseId == warehouseId && r.ItemId == itemId);
            Assert.Equal(42, row.Quantity);
        }

        // The source moves on; a replayed (or late) event re-reads the
        // absolute quantity — the old 42 can never come back.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var stock = await db.Stocks.SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
            stock.Quantity = 99;
            await db.SaveChangesAsync();
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var projector = scope.ServiceProvider.GetRequiredService<IReadModelProjector>();
            await projector.ProjectStockLevelAsync(warehouseId, itemId);
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var row = await db.StockLevelReadModels.AsNoTracking()
                .SingleAsync(r => r.WarehouseId == warehouseId && r.ItemId == itemId);
            Assert.Equal(99, row.Quantity);
        }
    }

    [Fact]
    public async Task OrderCommitted_ConsumerProjectsOrderReadModel()
    {
        var orderId = await _fixture.SeedSalesOrderAsync(customerId: 1, totalAmount: 250m);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterAnalyticsServices,
            x => x.AddConsumer<AnalyticsOrderCommittedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderCommittedIntegrationEvent { OrderId = orderId });
        Assert.True(await harness.Consumed.Any<OrderCommittedIntegrationEvent>());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
        var row = await db.OrderReadModels.AsNoTracking().SingleAsync(r => r.OrderId == orderId);
        Assert.Equal(250m, row.TotalAmount);
    }

    [Fact]
    public async Task OrderStatusChanged_Cancelled_ProjectsCancelledStatus()
    {
        // The projector reads the absolute source row, so the seeded order
        // already carries the Cancelled status the event announces.
        var orderId = await _fixture.SeedSalesOrderAsync(
            customerId: 1, totalAmount: 250m, status: OrderStatus.Cancelled);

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
        Assert.Equal(OrderStatus.Cancelled, row.Status);
    }

    private static int _itemIdCounter = 705_000_000;
}
