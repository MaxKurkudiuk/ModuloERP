using ERP.Contracts.Inventory;
using ERP.Contracts.Purchasing;
using ERP.Contracts.Sales;
using ERP.Core.Data;
using ERP.Core.Messaging;
using ERP.Core.Options;
using ERP.Core.Services;
using ERP.Modules.Inventory.Consumers;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Inventory.Services;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 5: the Inventory integration consumers (OrderCancelled stock
/// return, PurchaseOrderReceived inbound posting) against the shared container.
/// Single delivery goes through the in-memory test harness; idempotency is
/// asserted by calling the shared service twice — the exact code path the
/// consumer runs — which keeps the duplicate-delivery check deterministic
/// (the MT inbox MessageId dedup lands in Крок 7).
/// Stage 31 Крок 3: both consumers now journal the Analytics facts too (the
/// ORD-/PO- movement rows + absolute stock levels), so the harness also
/// registers the real fact-publish chain (IEventPublisher → IOutbox →
/// CoreDbContext) and the tests clean up the journal rows they create.
/// </summary>
[Collection("integration")]
public class InventoryConsumerTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids: warehouse ids come from the database identity; item,
    // order and PO ids are plain ints (no FKs). The high range never
    // collides with real data in the shared container.
    private static int _itemIdCounter = 700_000_000;
    private static int _orderIdCounter = 710_000_000;
    private static int _poIdCounter = 720_000_000;
    private static int _missingIdCounter = 730_000_000;

    /// <summary>
    /// Stage 31 Крок 3: the fact cascade journals through
    /// IEventPublisher → IOutbox → CoreDbContext. Real CoreDbContext on the
    /// shared Testcontainers DB is the established harness pattern (see
    /// AnalyticsConsumerTests); the journal rows the consumers create are
    /// deleted by the tests that run them.
    /// </summary>
    private void RegisterFactPublishers(IServiceCollection s)
    {
        s.AddDbContext<CoreDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
        s.AddOptions<OutboxOptions>();
        s.AddScoped<IOutbox, Outbox>();
        s.AddScoped<IEventPublisher, EventPublisher>();
        s.AddScoped<IStockFactPublisher, StockFactPublisher>();
        s.AddScoped<IOrderStockFactsPublisher, OrderStockFactsPublisher>();
    }

    /// <summary>
    /// Deletes the journal rows the fact publishers created for a synthetic
    /// item (the payload fragment is unique to the test).
    /// </summary>
    private async Task CleanupFactRowsAsync(int itemId)
    {
        var fragment = $"\"itemId\":{itemId}";
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        await db.OutboxMessages
            .Where(m => m.Payload.Contains(fragment))
            .ExecuteDeleteAsync();
    }

    private async Task<(int WarehouseId, int ItemId)> SeedWarehouseWithStockAsync(int quantity)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var warehouse = new Warehouse { Name = $"Склад {Guid.NewGuid():N}", Location = "Тест" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();

        var itemId = Interlocked.Increment(ref _itemIdCounter);
        db.Stocks.Add(new Stock { WarehouseId = warehouse.Id, ItemId = itemId, Quantity = quantity });
        await db.SaveChangesAsync();

        return (warehouse.Id, itemId);
    }

    private async Task<int> SeedWarehouseAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var warehouse = new Warehouse { Name = $"Склад {Guid.NewGuid():N}", Location = "Тест" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        return warehouse.Id;
    }

    [Fact]
    public async Task OrderCancelled_ConsumerReturnsStock_AndWritesOrdReference()
    {
        var (warehouseId, itemId) = await SeedWarehouseWithStockAsync(quantity: 10);
        var orderId = Interlocked.Increment(ref _orderIdCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                s.AddScoped<IStockReturnService, StockReturnService>();
                RegisterFactPublishers(s);
            },
            x => x.AddConsumer<InventoryOrderCancelledConsumer>());

        var message = new OrderCancelledIntegrationEvent
        {
            OrderId = orderId,
            WarehouseId = warehouseId,
            Items = [new OrderLineSnapshot { ItemId = itemId, Quantity = 5 }],
        };

        var harness = provider.GetRequiredService<ITestHarness>();
        try
        {
            await harness.Bus.Publish(message);
            Assert.True(await harness.Consumed.Any<OrderCancelledIntegrationEvent>());

            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

                var stock = await db.Stocks.AsNoTracking()
                    .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
                Assert.Equal(15, stock.Quantity);

                var movement = await db.StockMovements.AsNoTracking()
                    .SingleAsync(m => m.Reference == $"ORD-{orderId}");
                Assert.Equal(StockMovementType.Inbound, movement.Type);
                Assert.Equal(5, movement.Quantity);
                Assert.Equal($"Замовлення #{orderId}", movement.CreatedBy);
            }

            // Stage 31 Крок 3: the consumer also journaled the Analytics
            // facts - the ORD- movement row and the absolute post-return
            // level of the touched pair.
            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
                var factTypes = new[]
                {
                    typeof(StockLevelChangedIntegrationEvent).FullName!,
                    typeof(StockMovementRecordedIntegrationEvent).FullName!,
                };
                var facts = await db.OutboxMessages.AsNoTracking()
                    .Where(m => factTypes.Contains(m.Type)
                        && m.Payload.Contains($"\"itemId\":{itemId}"))
                    .ToListAsync();

                Assert.Contains(facts, f => f.Payload.Contains($"\"reference\":\"ORD-{orderId}\""));
                Assert.Contains(facts, f => f.Payload.Contains("\"quantity\":15"));
            }
        }
        finally
        {
            await CleanupFactRowsAsync(itemId);
        }
    }

    [Fact]
    public async Task OrderCancelled_RepeatedDelivery_IsNoOp()
    {
        var (warehouseId, itemId) = await SeedWarehouseWithStockAsync(quantity: 10);
        var orderId = Interlocked.Increment(ref _orderIdCounter);
        var lines = new List<StockReturnLine> { new(itemId, 5) };

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IStockReturnService>();
            await service.ReturnOrderStockAsync(orderId, warehouseId, lines);
            // Redelivery of the same cancellation fact: the ORD- reference
            // check must make the second call a no-op.
            await service.ReturnOrderStockAsync(orderId, warehouseId, lines);
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

            var stock = await db.Stocks.AsNoTracking()
                .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
            Assert.Equal(15, stock.Quantity);

            var movements = await db.StockMovements.AsNoTracking()
                .CountAsync(m => m.Reference == $"ORD-{orderId}");
            Assert.Equal(1, movements);
        }
    }

    [Fact]
    public async Task OrderCancelled_LegacyNullReferenceMovement_BlocksDoubleReturn()
    {
        // Крок 5 tail (decision D2): movements written by the legacy
        // OrderCancelledEventHandler carry no Reference. A replay of the same
        // cancellation fact through the consumer must not double-return the
        // stock, so the soft guard also matches the legacy signature
        // (warehouse + actor, no Reference).
        var (warehouseId, itemId) = await SeedWarehouseWithStockAsync(quantity: 10);
        var orderId = Interlocked.Increment(ref _orderIdCounter);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            db.StockMovements.Add(new StockMovement
            {
                SourceWarehouseId = warehouseId,
                TargetWarehouseId = null,
                ItemId = itemId,
                Type = StockMovementType.Inbound,
                Quantity = 5,
                Reference = null,
                CreatedBy = $"Замовлення #{orderId}",
                CreatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IStockReturnService>();
            await service.ReturnOrderStockAsync(
                orderId, warehouseId, [new StockReturnLine(itemId, 5)]);
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

            // Stock untouched: the legacy movement already returned it.
            var stock = await db.Stocks.AsNoTracking()
                .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
            Assert.Equal(10, stock.Quantity);

            // Still exactly one movement for the order — no second row under
            // either signature.
            var movements = await db.StockMovements.AsNoTracking()
                .CountAsync(m => m.Reference == $"ORD-{orderId}"
                    || (m.Reference == null && m.CreatedBy == $"Замовлення #{orderId}"));
            Assert.Equal(1, movements);
        }
    }

    [Fact]
    public async Task OrderCancelled_DuplicateItemLines_AreMergedPerItem()
    {
        // The unique (Reference, ItemId) index allows one movement per item
        // per document, so two lines sharing an item must be merged (the
        // quantities summed) instead of violating the index.
        var (warehouseId, itemId) = await SeedWarehouseWithStockAsync(quantity: 0);
        var orderId = Interlocked.Increment(ref _orderIdCounter);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IStockReturnService>();
            await service.ReturnOrderStockAsync(
                orderId,
                warehouseId,
                [new StockReturnLine(itemId, 3), new StockReturnLine(itemId, 2)]);
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

            var stock = await db.Stocks.AsNoTracking()
                .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
            Assert.Equal(5, stock.Quantity);

            var movement = await db.StockMovements.AsNoTracking()
                .SingleAsync(m => m.Reference == $"ORD-{orderId}");
            Assert.Equal(5, movement.Quantity);
        }
    }

    [Fact]
    public async Task OrderCancelled_MissingWarehouse_Throws()
    {
        // Post-commit semantics (approved Крок 5 deviation): a missing
        // warehouse propagates so MassTransit retries and eventually
        // dead-letters — the consumer cannot roll a committed cancellation
        // back the way the legacy in-transaction path did.
        var orderId = Interlocked.Increment(ref _orderIdCounter);
        var missingWarehouseId = Interlocked.Increment(ref _missingIdCounter);

        using var scope = _fixture.Factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IStockReturnService>();

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            service.ReturnOrderStockAsync(
                orderId, missingWarehouseId, [new StockReturnLine(1, 1)]));
    }

    [Fact]
    public async Task PurchaseOrderReceived_ConsumerPostsStock_AndWritesPoReference()
    {
        var warehouseId = await SeedWarehouseAsync();
        var itemId = Interlocked.Increment(ref _itemIdCounter);
        var poId = Interlocked.Increment(ref _poIdCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                s.AddScoped<IStockReceiptService, StockReceiptService>();
                RegisterFactPublishers(s);
            },
            x => x.AddConsumer<InventoryPurchaseOrderReceivedConsumer>());

        var message = new PurchaseOrderReceivedIntegrationEvent
        {
            PurchaseOrderId = poId,
            Number = $"PO-{poId}",
            WarehouseId = warehouseId,
            ReceivedBy = "Тестовий приймальник",
            Items = [new PurchaseOrderReceivedItem { ItemId = itemId, Quantity = 7 }],
        };

        var harness = provider.GetRequiredService<ITestHarness>();
        try
        {
            await harness.Bus.Publish(message);
            Assert.True(await harness.Consumed.Any<PurchaseOrderReceivedIntegrationEvent>());

            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

                var stock = await db.Stocks.AsNoTracking()
                    .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
                Assert.Equal(7, stock.Quantity);

                var movement = await db.StockMovements.AsNoTracking()
                    .SingleAsync(m => m.Reference == $"PO-{poId}");
                Assert.Equal(StockMovementType.Inbound, movement.Type);
                Assert.Equal(7, movement.Quantity);
                Assert.Equal("Тестовий приймальник", movement.CreatedBy);
            }

            // Stage 31 Крок 3: the receipt service also journaled the
            // Analytics facts - the PO- movement row and the absolute
            // post-receipt level.
            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
                var factTypes = new[]
                {
                    typeof(StockLevelChangedIntegrationEvent).FullName!,
                    typeof(StockMovementRecordedIntegrationEvent).FullName!,
                };
                var facts = await db.OutboxMessages.AsNoTracking()
                    .Where(m => factTypes.Contains(m.Type)
                        && m.Payload.Contains($"\"itemId\":{itemId}"))
                    .ToListAsync();

                Assert.Contains(facts, f => f.Payload.Contains($"\"reference\":\"PO-{poId}\""));
                Assert.Contains(facts, f => f.Payload.Contains("\"quantity\":7"));
            }
        }
        finally
        {
            await CleanupFactRowsAsync(itemId);
        }
    }

    [Fact]
    public async Task PurchaseOrderReceived_RepeatedDelivery_IsNoOp()
    {
        var warehouseId = await SeedWarehouseAsync();
        var itemId = Interlocked.Increment(ref _itemIdCounter);
        var poId = Interlocked.Increment(ref _poIdCounter);
        var lines = new List<StockReceiptLine> { new(itemId, 7) };

        try
        {
            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var service = scope.ServiceProvider.GetRequiredService<IStockReceiptService>();
                await service.PostReceivedAsync(poId, warehouseId, "Тест", lines);
                // Redelivery (or /repost): the PO- reference check makes the
                // second call a no-op.
                await service.PostReceivedAsync(poId, warehouseId, "Тест", lines);
            }

            using (var scope = _fixture.Factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

                var stock = await db.Stocks.AsNoTracking()
                    .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
                Assert.Equal(7, stock.Quantity);

                var movements = await db.StockMovements.AsNoTracking()
                    .CountAsync(m => m.Reference == $"PO-{poId}");
                Assert.Equal(1, movements);
            }
        }
        finally
        {
            // The first post journaled the Analytics facts (the no-op path
            // publishes nothing); remove them for the shared container.
            await CleanupFactRowsAsync(itemId);
        }
    }
}
