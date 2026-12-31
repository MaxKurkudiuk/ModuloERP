extern alias inventorysvc;

using System.Text.Json;
using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Core.Messaging;
using ERP.Modules.Inventory;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Inventory.Services;
using MassTransit;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 2 (architect N3 / review C1 regression): the extracted
/// service publishes through the MassTransit bus outbox on
/// <c>inventory."OutboxMessage"</c>, and MassTransit 8.5.13 only <i>tracks</i>
/// those rows in the DbContext — they reach the database on the next
/// <c>SaveChangesAsync</c>. <c>BusEventPublisher</c> (the service-local
/// <c>IEventPublisher</c>) must therefore flush the context itself; every
/// module write path publishes <b>after</b> its own business commit, so
/// without the flush a post-commit fact is silently dropped when the scope
/// disposes.
/// <para>
/// Why this lives in a harness instead of the shared factory: the shared
/// fixture runs <c>Messaging:Mode=InProcess</c> with the bus disabled — no
/// bus is registered there, so <c>BusEventPublisher</c> never resolves and no
/// bus-outbox row can ever appear (the same reason
/// <see cref="OutboxBusRollbackTests"/> builds a minimal bus-configured
/// provider on the shared container). Persistence — not delivery — is what
/// the flush controls: the in-memory transport needs no broker, and delivery
/// is covered by the consumer harness tests. The real
/// <c>ERP.Services.Inventory.Messaging.BusEventPublisher</c> and the real
/// <see cref="InventoryDbContext"/> run here; nothing is re-implemented.
/// </para>
/// <para>
/// Row matching is empirically verified (temporary probe, removed): MassTransit
/// writes the body as an <b>indented message envelope</b>
/// (<c>application/vnd.masstransit+json</c>) — the contract payload sits under
/// a <c>"message"</c> element with camelCase property names, and the
/// <c>MessageType</c> column holds a semicolon-joined URN list
/// (<c>urn:message:{Namespace}:{Type};...</c>). Raw <c>"property":value</c>
/// substring matching is therefore unreliable; rows are located by a unique
/// correlation marker (an envelope field value, format-independent) and the
/// payload is parsed with <see cref="JsonDocument"/>, case-insensitively.
/// </para>
/// </summary>
[Collection("integration")]
public class InventoryServiceOutboxFlushTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids in a range no other suite uses (InventoryConsumerTests
    // occupies 700M-730M): movements/stocks key on them and the outbox
    // assertions match a unique correlation marker, so cross-test
    // interference is impossible even though the container is shared.
    private static int _publisherItemIdCounter = 800_000_000;
    private static int _serviceItemIdCounter = 810_000_000;
    // Stage 32 Крок 4: receipt/cancellation facts through the service graph.
    // A fresh range (820M items / 830M order+PO ids) so the new movements and
    // stocks never collide with the adjust/transfer suites above.
    private static int _serviceGraphItemIdCounter = 820_000_000;
    private static int _serviceGraphOrderIdCounter = 830_000_000;

    /// <summary>
    /// Minimal bus-configured provider on the shared container: the exact
    /// outbox wiring the service registers (single context, Postgres without
    /// the advisory-lock scaffolding, bus outbox) plus the production
    /// <c>BusEventPublisher</c> as the module's <c>IEventPublisher</c>.
    /// <paramref name="registerModule"/> adds the shared module composition
    /// point (<c>AddInventoryModule</c>) for the service-level tests.
    /// </summary>
    private ServiceProvider BuildBusProvider(Action<IServiceCollection>? registerModule = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<InventoryDbContext>(options =>
            options.UseNpgsql(_fixture.ConnectionString));
        registerModule?.Invoke(services);

        services.AddMassTransit(bus =>
        {
            // In-memory transport: the test exercises outbox persistence
            // (database writes only); no broker is involved and the delivery
            // service never runs.
            bus.UsingInMemory();
            bus.AddEntityFrameworkOutbox<InventoryDbContext>(outbox =>
            {
                outbox.UsePostgres(false);
                outbox.UseBusOutbox();
            });
        });

        services.AddScoped<IEventPublisher,
            inventorysvc::ERP.Services.Inventory.Messaging.BusEventPublisher>();
        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Unwraps the contract payload out of the envelope body. The "message"
    /// element is located case-insensitively; an un-wrapped body falls back to
    /// the root element. The returned element outlives the parse document.
    /// </summary>
    private static JsonElement ReadPayload(OutboxMessage row)
    {
        using var document = JsonDocument.Parse(row.Body);
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Object, root.ValueKind);

        foreach (var property in root.EnumerateObject())
            if (string.Equals(property.Name, "message", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Object)
                return property.Value.Clone();

        return root.Clone();
    }

    private static bool TryGetProperty(
        JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
            foreach (var property in element.EnumerateObject())
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }

        value = default;
        return false;
    }

    private static int ReadInt(JsonElement payload, string propertyName)
    {
        Assert.True(
            TryGetProperty(payload, propertyName, out var value),
            $"The message payload has no '{propertyName}' property.");
        return value.GetInt32();
    }

    private static string ReadString(JsonElement payload, string propertyName)
    {
        Assert.True(
            TryGetProperty(payload, propertyName, out var value),
            $"The message payload has no '{propertyName}' property.");
        return value.GetString()!;
    }

    /// <summary>
    /// The URN fragment MassTransit stores in the <c>MessageType</c> column
    /// for a contract type (the column holds a semicolon-joined URN list).
    /// </summary>
    private static string MessageTypeUrn(Type messageType)
        => $"urn:message:{messageType.Namespace}:{messageType.Name}";

    /// <summary>
    /// Deletes the bus-outbox rows the test created: messages by correlation
    /// marker, then their <see cref="OutboxState"/> batches. Keeps the shared
    /// container clean for other suites (and for the smoke host's outbox
    /// dispatcher, which would otherwise pick up orphan rows whose recorded
    /// destinationAddress is an in-memory loopback URI).
    /// </summary>
    private static async Task CleanupOutboxRowsAsync(InventoryDbContext db, string marker)
    {
        var outboxIds = await db.Set<OutboxMessage>()
            .Where(m => m.Body.Contains(marker))
            .Select(m => m.OutboxId)
            .ToListAsync();

        await db.Set<OutboxMessage>()
            .Where(m => m.Body.Contains(marker))
            .ExecuteDeleteAsync();

        var ids = outboxIds.Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToList();
        if (ids.Count > 0)
            await db.Set<OutboxState>()
                .Where(s => ids.Contains(s.OutboxId))
                .ExecuteDeleteAsync();
    }

    /// <summary>Movements first (FK to warehouses), then stocks, then the warehouse.</summary>
    private static async Task CleanupStockRowsAsync(
        InventoryDbContext db, int warehouseId, int itemId)
    {
        await db.StockMovements
            .Where(m => (m.SourceWarehouseId == warehouseId
                         || m.TargetWarehouseId == warehouseId)
                        && m.ItemId == itemId)
            .ExecuteDeleteAsync();
        await db.Stocks
            .Where(s => s.WarehouseId == warehouseId && s.ItemId == itemId)
            .ExecuteDeleteAsync();
    }

    [Fact]
    public async Task PublishAsync_PersistsOutboxRow_ThroughThePublisherFlush()
    {
        var itemId = Interlocked.Increment(ref _publisherItemIdCounter);
        var marker = $"outbox-flush-{Guid.NewGuid():N}";

        await using var provider = BuildBusProvider();
        await using var scope = provider.CreateAsyncScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();

        try
        {
            // The unique correlation marker locates the row regardless of the
            // serializer's formatting; the payload itself is asserted from the
            // parsed envelope.
            await publisher.PublishAsync(new StockLevelChangedIntegrationEvent
            {
                WarehouseId = 1,
                ItemId = itemId,
                Quantity = 42,
                OccurredAt = DateTime.UtcNow,
                CorrelationId = marker,
            });

            // The regression: MassTransit only tracks the row; it is in the
            // database because BusEventPublisher flushed InventoryDbContext.
            // Remove the flush and this assertion finds nothing (the tracked
            // row dies with the scope).
            await using var verifyScope = provider.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<InventoryDbContext>();

            var rows = await verifyDb.Set<OutboxMessage>()
                .Where(m => m.Body.Contains(marker))
                .ToListAsync();

            Assert.Single(rows);
            Assert.Contains(
                MessageTypeUrn(typeof(StockLevelChangedIntegrationEvent)),
                rows[0].MessageType);

            var payload = ReadPayload(rows[0]);
            Assert.Equal(itemId, ReadInt(payload, "itemId"));
            Assert.Equal(42, ReadInt(payload, "quantity"));

            await CleanupOutboxRowsAsync(verifyDb, marker);
            Assert.Equal(0, await verifyDb.Set<OutboxMessage>()
                .CountAsync(m => m.Body.Contains(marker)));
        }
        finally
        {
            // A failed assertion must not leave orphan rows behind.
            await using var cleanupScope = provider.CreateAsyncScope();
            await CleanupOutboxRowsAsync(
                cleanupScope.ServiceProvider.GetRequiredService<InventoryDbContext>(), marker);
        }
    }

    [Fact]
    public async Task PublishAsync_StampsAmbientCorrelation_WithoutOverwritingExplicit()
    {
        var ambientId = $"corr-{Guid.NewGuid():N}";
        var explicitId = $"explicit-{Guid.NewGuid():N}";
        var nameA = $"WH corr {Guid.NewGuid():N}";
        var nameB = $"WH expl {Guid.NewGuid():N}";

        await using var provider = BuildBusProvider();
        CorrelationContext.CurrentCorrelationId = ambientId;
        try
        {
            await using var scope = provider.CreateAsyncScope();
            var publisher = scope.ServiceProvider.GetRequiredService<IEventPublisher>();

            // Unset id -> stamped from the ambient CorrelationContext.
            await publisher.PublishAsync(new WarehouseChangedIntegrationEvent
            {
                WarehouseId = 1,
                Name = nameA,
                Location = "Тест",
                ChangeType = WarehouseChangeType.Created,
            });

            // Set id -> the caller's value wins (mirrors ERP.Core's EventPublisher).
            await publisher.PublishAsync(new WarehouseChangedIntegrationEvent
            {
                WarehouseId = 2,
                Name = nameB,
                Location = "Тест",
                ChangeType = WarehouseChangeType.Updated,
                CorrelationId = explicitId,
            });

            await using var verifyScope = provider.CreateAsyncScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<InventoryDbContext>();

            var rowA = await verifyDb.Set<OutboxMessage>()
                .SingleAsync(m => m.Body.Contains(nameA));
            Assert.Equal(ambientId, ReadString(ReadPayload(rowA), "correlationId"));

            var rowB = await verifyDb.Set<OutboxMessage>()
                .SingleAsync(m => m.Body.Contains(nameB));
            var payloadB = ReadPayload(rowB);
            Assert.Equal(explicitId, ReadString(payloadB, "correlationId"));
            Assert.DoesNotContain(ambientId, rowB.Body);
        }
        finally
        {
            CorrelationContext.CurrentCorrelationId = null;
            await using var cleanupScope = provider.CreateAsyncScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            await CleanupOutboxRowsAsync(cleanupDb, nameA);
            await CleanupOutboxRowsAsync(cleanupDb, nameB);
        }
    }

    [Fact]
    public async Task AdjustStock_ThroughServiceGraph_PersistsLevelAndMovementFacts()
    {
        var itemId = Interlocked.Increment(ref _serviceItemIdCounter);
        var marker = $"outbox-adjust-{Guid.NewGuid():N}";

        await using var provider = BuildBusProvider(s =>
        {
            // The same composition point the extracted service uses.
            s.AddInventoryModule();
            s.AddScoped<ICatalogReader, EmptyCatalogReader>();
        });

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var inventory = scope.ServiceProvider.GetRequiredService<IInventoryService>();

        var warehouse = new Warehouse
        {
            Name = $"Склад outbox {Guid.NewGuid():N}",
            Location = "Тест",
        };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();

        try
        {
            // BusEventPublisher stamps the ambient correlation onto every
            // fact; the marker doubles as the row locator.
            CorrelationContext.CurrentCorrelationId = marker;
            try
            {
                var result = await inventory.AdjustStockAsync(
                    new AdjustStockDto
                    {
                        WarehouseId = warehouse.Id,
                        ItemId = itemId,
                        Quantity = 5,
                    },
                    "Тест автор");

                Assert.Equal(5, result.Quantity);

                // The business change committed...
                var stock = await db.Stocks.SingleAsync(
                    s => s.WarehouseId == warehouse.Id && s.ItemId == itemId);
                Assert.Equal(5, stock.Quantity);
                var movement = await db.StockMovements.SingleAsync(
                    m => m.SourceWarehouseId == warehouse.Id && m.ItemId == itemId);
                Assert.Equal(StockMovementType.Inbound, movement.Type);
            }
            finally
            {
                CorrelationContext.CurrentCorrelationId = null;
            }

            // ...and both post-commit facts (level + movement) reached
            // inventory."OutboxMessage" through the service publisher.
            var rows = await db.Set<OutboxMessage>()
                .Where(m => m.Body.Contains(marker))
                .ToListAsync();
            Assert.Equal(2, rows.Count);

            var levelRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockLevelChangedIntegrationEvent)))).ToList();
            var movementRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockMovementRecordedIntegrationEvent)))).ToList();
            Assert.Single(levelRows);
            Assert.Single(movementRows);

            var level = ReadPayload(levelRows[0]);
            Assert.Equal(itemId, ReadInt(level, "itemId"));
            Assert.Equal(warehouse.Id, ReadInt(level, "warehouseId"));
            Assert.Equal(5, ReadInt(level, "quantity")); // absolute post-change quantity

            var movementPayload = ReadPayload(movementRows[0]);
            Assert.Equal(itemId, ReadInt(movementPayload, "itemId"));
            Assert.Equal(warehouse.Id, ReadInt(movementPayload, "sourceWarehouseId"));
        }
        finally
        {
            await CleanupStockRowsAsync(db, warehouse.Id, itemId);
            await db.Warehouses.Where(w => w.Id == warehouse.Id).ExecuteDeleteAsync();
            await CleanupOutboxRowsAsync(db, marker);
        }
    }

    [Fact]
    public async Task TransferStock_ThroughServiceGraph_PersistsBothLegFactsAndMovement()
    {
        var itemId = Interlocked.Increment(ref _serviceItemIdCounter);
        var marker = $"outbox-transfer-{Guid.NewGuid():N}";

        await using var provider = BuildBusProvider(s =>
        {
            s.AddInventoryModule();
            s.AddScoped<ICatalogReader, EmptyCatalogReader>();
        });

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var inventory = scope.ServiceProvider.GetRequiredService<IInventoryService>();

        var from = new Warehouse { Name = $"Склад xfer {Guid.NewGuid():N}", Location = "Тест" };
        var to = new Warehouse { Name = $"Склад xfer {Guid.NewGuid():N}", Location = "Тест" };
        db.Warehouses.AddRange(from, to);
        // Warehouse ids come from the database identity — save first, then
        // reference them (a Stock seeded with the pre-save 0 id violates
        // FK_Stocks_Warehouses_WarehouseId).
        await db.SaveChangesAsync();
        db.Stocks.Add(new Stock { WarehouseId = from.Id, ItemId = itemId, Quantity = 10 });
        await db.SaveChangesAsync();

        try
        {
            CorrelationContext.CurrentCorrelationId = marker;
            try
            {
                var result = await inventory.TransferStockAsync(
                    new TransferStockDto
                    {
                        FromWarehouseId = from.Id,
                        ToWarehouseId = to.Id,
                        ItemId = itemId,
                        Quantity = 3,
                    },
                    "Тест автор");

                // Source leg decremented (10 - 3).
                Assert.Equal(7, result.Quantity);

                var movement = await db.StockMovements.SingleAsync(
                    m => m.SourceWarehouseId == from.Id && m.TargetWarehouseId == to.Id
                         && m.ItemId == itemId);
                Assert.Equal(StockMovementType.Transfer, movement.Type);
                Assert.Equal(3, movement.Quantity);
            }
            finally
            {
                CorrelationContext.CurrentCorrelationId = null;
            }

            // Both level legs + the movement fact: three post-commit rows.
            var rows = await db.Set<OutboxMessage>()
                .Where(m => m.Body.Contains(marker))
                .ToListAsync();
            Assert.Equal(3, rows.Count);

            var levelRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockLevelChangedIntegrationEvent)))).ToList();
            var movementRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockMovementRecordedIntegrationEvent)))).ToList();
            Assert.Equal(2, levelRows.Count);
            Assert.Single(movementRows);

            // Each leg carries its own absolute post-change quantity.
            var legQuantities = levelRows
                .Select(r => ReadInt(ReadPayload(r), "quantity"))
                .OrderBy(q => q)
                .ToList();
            Assert.Equal(new[] { 3, 7 }, legQuantities);
            foreach (var row in levelRows)
            {
                var leg = ReadPayload(row);
                Assert.Equal(itemId, ReadInt(leg, "itemId"));
                var warehouseId = ReadInt(leg, "warehouseId");
                Assert.True(warehouseId == from.Id || warehouseId == to.Id);
            }

            var movementPayload = ReadPayload(movementRows[0]);
            Assert.Equal(itemId, ReadInt(movementPayload, "itemId"));
            Assert.Equal(from.Id, ReadInt(movementPayload, "sourceWarehouseId"));
            Assert.Equal(to.Id, ReadInt(movementPayload, "targetWarehouseId"));
            Assert.Equal(3, ReadInt(movementPayload, "quantity"));
        }
        finally
        {
            await CleanupStockRowsAsync(db, from.Id, itemId);
            await CleanupStockRowsAsync(db, to.Id, itemId);
            await db.Warehouses
                .Where(w => w.Id == from.Id || w.Id == to.Id)
                .ExecuteDeleteAsync();
            await CleanupOutboxRowsAsync(db, marker);
        }
    }

    /// <summary>
    /// Stage 32 Крок 4 (test plan: "StockReturnService/StockReceiptService/
    /// adjust/transfer публікують StockLevelChangedIntegrationEvent через
    /// сервісний outbox"): the receipt path publishes its post-commit facts
    /// through the service graph's <c>BusEventPublisher</c>. One stock line of
    /// 7 on an empty warehouse → exactly one absolute level fact (7) and one
    /// movement fact keyed <c>PO-{poId}</c> (Inbound, 7).
    /// </summary>
    [Fact]
    public async Task PostReceipt_ThroughServiceGraph_PersistsLevelAndMovementFacts()
    {
        var itemId = Interlocked.Increment(ref _serviceGraphItemIdCounter);
        var poId = Interlocked.Increment(ref _serviceGraphOrderIdCounter);
        var marker = $"outbox-receipt-{Guid.NewGuid():N}";

        await using var provider = BuildBusProvider(s =>
        {
            // The same composition point the extracted service uses.
            s.AddInventoryModule();
            s.AddScoped<ICatalogReader, EmptyCatalogReader>();
        });

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var receipts = scope.ServiceProvider.GetRequiredService<IStockReceiptService>();

        var warehouse = new Warehouse
        {
            Name = $"Склад receipt {Guid.NewGuid():N}",
            Location = "Тест",
        };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();

        try
        {
            // BusEventPublisher stamps the ambient correlation onto every fact;
            // the marker doubles as the row locator.
            CorrelationContext.CurrentCorrelationId = marker;
            try
            {
                await receipts.PostReceivedAsync(
                    poId, warehouse.Id, "Тест автор",
                    [new StockReceiptLine(itemId, 7)]);

                // The receipt committed: a new stock row at the posted quantity
                // and one inbound journal row keyed PO-{poId}.
                var stock = await db.Stocks.SingleAsync(
                    s => s.WarehouseId == warehouse.Id && s.ItemId == itemId);
                Assert.Equal(7, stock.Quantity);
                var movement = await db.StockMovements.SingleAsync(
                    m => m.SourceWarehouseId == warehouse.Id && m.ItemId == itemId);
                Assert.Equal(StockMovementType.Inbound, movement.Type);
                Assert.Equal($"PO-{poId}", movement.Reference);
            }
            finally
            {
                CorrelationContext.CurrentCorrelationId = null;
            }

            // ...and both post-commit facts reached inventory."OutboxMessage".
            var rows = await db.Set<OutboxMessage>()
                .Where(m => m.Body.Contains(marker))
                .ToListAsync();
            Assert.Equal(2, rows.Count);

            var levelRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockLevelChangedIntegrationEvent)))).ToList();
            var movementRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockMovementRecordedIntegrationEvent)))).ToList();
            Assert.Single(levelRows);
            Assert.Single(movementRows);

            var level = ReadPayload(levelRows[0]);
            Assert.Equal(itemId, ReadInt(level, "itemId"));
            Assert.Equal(warehouse.Id, ReadInt(level, "warehouseId"));
            Assert.Equal(7, ReadInt(level, "quantity")); // absolute post-change quantity

            var movementPayload = ReadPayload(movementRows[0]);
            Assert.Equal(itemId, ReadInt(movementPayload, "itemId"));
            Assert.Equal(warehouse.Id, ReadInt(movementPayload, "sourceWarehouseId"));
            Assert.Equal(7, ReadInt(movementPayload, "quantity"));
            Assert.Equal("Inbound", ReadString(movementPayload, "type"));
            Assert.Equal($"PO-{poId}", ReadString(movementPayload, "reference"));
        }
        finally
        {
            await CleanupStockRowsAsync(db, warehouse.Id, itemId);
            await db.Warehouses.Where(w => w.Id == warehouse.Id).ExecuteDeleteAsync();
            await CleanupOutboxRowsAsync(db, marker);
        }
    }

    /// <summary>
    /// Stage 32 Крок 4: the cancellation cascade runs the EXACT sequence
    /// <see cref="ERP.Modules.Inventory.Consumers.InventoryOrderCancelledConsumer"/>
    /// executes — <c>ReturnOrderStockAsync</c> (which does NOT publish itself,
    /// decision D1) followed by <c>PublishCancellationFactsAsync</c>. Seeded
    /// stock 10 + returned 5 → one absolute level fact (15) and one movement
    /// fact keyed <c>ORD-{orderId}</c>.
    /// </summary>
    [Fact]
    public async Task CancelOrderFacts_ThroughServiceGraph_PersistLevelAndMovement()
    {
        var itemId = Interlocked.Increment(ref _serviceGraphItemIdCounter);
        var orderId = Interlocked.Increment(ref _serviceGraphOrderIdCounter);
        var marker = $"outbox-cancel-{Guid.NewGuid():N}";

        await using var provider = BuildBusProvider(s =>
        {
            s.AddInventoryModule();
            s.AddScoped<ICatalogReader, EmptyCatalogReader>();
        });

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var returns = scope.ServiceProvider.GetRequiredService<IStockReturnService>();
        var facts = scope.ServiceProvider.GetRequiredService<IOrderStockFactsPublisher>();

        var warehouse = new Warehouse
        {
            Name = $"Склад cancel {Guid.NewGuid():N}",
            Location = "Тест",
        };
        db.Warehouses.Add(warehouse);
        // Warehouse ids come from the database identity — save first, then seed
        // the stock row the cancellation returns into (10 units).
        await db.SaveChangesAsync();
        db.Stocks.Add(new Stock { WarehouseId = warehouse.Id, ItemId = itemId, Quantity = 10 });
        await db.SaveChangesAsync();

        try
        {
            CorrelationContext.CurrentCorrelationId = marker;
            try
            {
                // The consumer's exact post-commit sequence.
                await returns.ReturnOrderStockAsync(
                    orderId, warehouse.Id, [new StockReturnLine(itemId, 5)]);
                await facts.PublishCancellationFactsAsync(
                    orderId, warehouse.Id, [itemId]);

                // 10 + 5 returned = 15 absolute, one ORD-{orderId} inbound row.
                var stock = await db.Stocks.SingleAsync(
                    s => s.WarehouseId == warehouse.Id && s.ItemId == itemId);
                Assert.Equal(15, stock.Quantity);
                var movement = await db.StockMovements.SingleAsync(
                    m => m.Reference == $"ORD-{orderId}" && m.ItemId == itemId);
                Assert.Equal(StockMovementType.Inbound, movement.Type);
            }
            finally
            {
                CorrelationContext.CurrentCorrelationId = null;
            }

            var rows = await db.Set<OutboxMessage>()
                .Where(m => m.Body.Contains(marker))
                .ToListAsync();
            Assert.Equal(2, rows.Count);

            var levelRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockLevelChangedIntegrationEvent)))).ToList();
            var movementRows = rows.Where(r => r.MessageType.Contains(
                MessageTypeUrn(typeof(StockMovementRecordedIntegrationEvent)))).ToList();
            Assert.Single(levelRows);
            Assert.Single(movementRows);

            var level = ReadPayload(levelRows[0]);
            Assert.Equal(itemId, ReadInt(level, "itemId"));
            Assert.Equal(warehouse.Id, ReadInt(level, "warehouseId"));
            Assert.Equal(15, ReadInt(level, "quantity")); // absolute post-change quantity

            var movementPayload = ReadPayload(movementRows[0]);
            Assert.Equal(itemId, ReadInt(movementPayload, "itemId"));
            Assert.Equal(warehouse.Id, ReadInt(movementPayload, "sourceWarehouseId"));
            Assert.Equal($"ORD-{orderId}", ReadString(movementPayload, "reference"));
        }
        finally
        {
            await CleanupStockRowsAsync(db, warehouse.Id, itemId);
            await db.Warehouses.Where(w => w.Id == warehouse.Id).ExecuteDeleteAsync();
            await CleanupOutboxRowsAsync(db, marker);
        }
    }

    /// <summary>
    /// Stage 32 Крок 4 (test plan: "повторна доставка не створює дубль"): a
    /// redelivered cancellation re-runs the whole consumer sequence. The
    /// <c>ORD-{orderId}</c> movement Reference makes the second return a no-op,
    /// so the stock stays at 15 and exactly one journal row exists. The cascade
    /// re-publishes idempotent facts by design, so the fact-row count is NOT the
    /// invariant — the business rows are.
    /// </summary>
    [Fact]
    public async Task CancelOrderFacts_Redelivery_DoesNotDuplicateStockOrMovements()
    {
        var itemId = Interlocked.Increment(ref _serviceGraphItemIdCounter);
        var orderId = Interlocked.Increment(ref _serviceGraphOrderIdCounter);
        var marker = $"outbox-cancel-redelivery-{Guid.NewGuid():N}";

        await using var provider = BuildBusProvider(s =>
        {
            s.AddInventoryModule();
            s.AddScoped<ICatalogReader, EmptyCatalogReader>();
        });

        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var returns = scope.ServiceProvider.GetRequiredService<IStockReturnService>();
        var facts = scope.ServiceProvider.GetRequiredService<IOrderStockFactsPublisher>();

        var warehouse = new Warehouse
        {
            Name = $"Склад cancel-retry {Guid.NewGuid():N}",
            Location = "Тест",
        };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        db.Stocks.Add(new Stock { WarehouseId = warehouse.Id, ItemId = itemId, Quantity = 10 });
        await db.SaveChangesAsync();

        try
        {
            CorrelationContext.CurrentCorrelationId = marker;
            try
            {
                // A redelivered cancellation re-runs the consumer sequence twice.
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    await returns.ReturnOrderStockAsync(
                        orderId, warehouse.Id, [new StockReturnLine(itemId, 5)]);
                    await facts.PublishCancellationFactsAsync(
                        orderId, warehouse.Id, [itemId]);
                }

                var stock = await db.Stocks.SingleAsync(
                    s => s.WarehouseId == warehouse.Id && s.ItemId == itemId);
                Assert.Equal(15, stock.Quantity);
                var movements = await db.StockMovements
                    .Where(m => m.Reference == $"ORD-{orderId}" && m.ItemId == itemId)
                    .ToListAsync();
                Assert.Single(movements);
            }
            finally
            {
                CorrelationContext.CurrentCorrelationId = null;
            }
        }
        finally
        {
            await CleanupStockRowsAsync(db, warehouse.Id, itemId);
            await db.Warehouses.Where(w => w.Id == warehouse.Id).ExecuteDeleteAsync();
            await CleanupOutboxRowsAsync(db, marker);
        }
    }

    /// <summary>
    /// Catalog stub for the service-graph harness: an unknown item degrades
    /// to the "—" display values exactly as the real reader does on failure.
    /// </summary>
    private sealed class EmptyCatalogReader : ICatalogReader
    {
        public Task<CatalogItemSnapshot?> GetItemAsync(
            int itemId, CancellationToken cancellationToken = default)
            => Task.FromResult<CatalogItemSnapshot?>(null);

        public Task<IReadOnlyList<CatalogItemSnapshot>> GetItemsAsync(
            IEnumerable<int> itemIds, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<CatalogItemSnapshot>>([]);
    }
}