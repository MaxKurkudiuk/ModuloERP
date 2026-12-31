extern alias inventorysvc;

using ERP.Contracts.Core;
using ERP.Core.DTOs;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StockReadService = inventorysvc::ERP.Services.Inventory.Services.StockReadService;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 32 Крок 2 (test plan: InventoryReadQueryTests): the extracted
/// service's own read side — <c>StockReadService</c> over the shared
/// <see cref="InventoryDbContext"/> + an <see cref="ICatalogReader"/> stub —
/// must keep the exact contract the retired Analytics queries served:
/// the 404 gate message for unknown warehouses, paging clamps
/// (Page ≥ 1, PageSize 1..100), <c>CreatedAt DESC, Id DESC</c> ordering,
/// transfer matching on both warehouse sides, UTC date bounds (bare
/// frontend dates included), "—" name fallbacks and the
/// <see cref="PagedResult{T}"/> shape.
/// <para>
/// Unit-style against the real shared database (the established harness
/// pattern): rows are seeded through the same <see cref="InventoryDbContext"/>
/// the service reads, with unique names/synthetic item ids in the 800M range
/// so no other suite's data can leak into the assertions. Item codes/names
/// come from the stub — the HTTP degradation of the real reader is covered
/// separately in <see cref="HttpCatalogReaderDegradationTests"/>.
/// </para>
/// </summary>
[Collection("integration")]
public class InventoryReadQueryTests(TestFixture fixture) : IDisposable
{
    private readonly TestFixture _fixture = fixture;

    // One DI scope per test (xUnit disposes the class instance after each
    // fact); the StockReadService shares its DbContext's lifetime.
    private IServiceScope? _scope;

    public void Dispose() => _scope?.Dispose();

    // Synthetic item/warehouse ids no other suite uses (InventoryConsumerTests
    // occupies 700M-730M); every query filters on this test's own warehouse,
    // so leftover rows cannot perturb the assertions.
    private static int _readItemIdCounter = 800_100_000;
    private static int _missingWarehouseIdCounter = 800_200_000;

    /// <summary>Item snapshots served by the stub catalog reader.</summary>
    private sealed class StubCatalogReader(params CatalogItemSnapshot[] items) : ICatalogReader
    {
        public Task<CatalogItemSnapshot?> GetItemAsync(
            int itemId, CancellationToken cancellationToken = default)
            => Task.FromResult(items.FirstOrDefault(i => i.Id == itemId));

        public Task<IReadOnlyList<CatalogItemSnapshot>> GetItemsAsync(
            IEnumerable<int> itemIds, CancellationToken cancellationToken = default)
        {
            var ids = itemIds.Distinct().ToList();
            return Task.FromResult<IReadOnlyList<CatalogItemSnapshot>>(
                items.Where(i => ids.Contains(i.Id)).ToList());
        }
    }

    private (StockReadService Service, InventoryDbContext Db) CreateService(
        StubCatalogReader catalog)
    {
        _scope = _fixture.Factory.Services.CreateScope();
        var db = _scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return (new StockReadService(db, catalog), db);
    }

    private async Task<int> SeedWarehouseAsync(InventoryDbContext db, string prefix)
    {
        var warehouse = new Warehouse { Name = $"{prefix} {Guid.NewGuid():N}", Location = "Тест" };
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        return warehouse.Id;
    }

    private async Task<StockMovement> SeedMovementAsync(
        InventoryDbContext db,
        int sourceWarehouseId,
        int? targetWarehouseId,
        int itemId,
        StockMovementType type,
        int quantity,
        DateTime createdAt,
        string createdBy = "Тест читач")
    {
        var movement = new StockMovement
        {
            SourceWarehouseId = sourceWarehouseId,
            TargetWarehouseId = targetWarehouseId,
            ItemId = itemId,
            Type = type,
            Quantity = quantity,
            CreatedBy = createdBy,
            CreatedAt = createdAt,
        };
        db.StockMovements.Add(movement);
        await db.SaveChangesAsync();
        return movement;
    }

    [Fact]
    public async Task GetStockLevels_UnknownWarehouse_ThrowsMonolithParityMessage()
    {
        var (service, _) = CreateService(new StubCatalogReader());
        var unknownId = Interlocked.Increment(ref _missingWarehouseIdCounter);

        // Parity with the retired Analytics GetStockLevelsQuery: the unknown
        // warehouse is a 404 gate (the service's ExceptionHandlingMiddleware
        // maps KeyNotFoundException to 404 problem+json), never an empty list.
        var exception = await Assert.ThrowsAsync<KeyNotFoundException>(
            () => service.GetStockLevelsAsync(unknownId));

        Assert.Equal($"Склад з Id={unknownId} не знайдено.", exception.Message);
    }

    [Fact]
    public async Task GetStockLevels_ReturnsRowsOrderedByIdWithCatalogNames()
    {
        var itemA = Interlocked.Increment(ref _readItemIdCounter);
        var itemB = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(itemA, "SKU-RA", "Товар А", 10m),
            new CatalogItemSnapshot(itemB, "SKU-RB", "Товар Б", 20m)));

        var warehouseId = await SeedWarehouseAsync(db, "WH read");
        db.Stocks.AddRange(
            new Stock { WarehouseId = warehouseId, ItemId = itemB, Quantity = 7 },
            new Stock { WarehouseId = warehouseId, ItemId = itemA, Quantity = 3 });
        await db.SaveChangesAsync();

        var levels = await service.GetStockLevelsAsync(warehouseId);

        // OrderBy(s => s.Id): the first-seeded stock row leads regardless of
        // insertion order inside the batch.
        Assert.Equal(2, levels.Count);
        Assert.Equal(itemB, levels[0].ItemId);
        Assert.Equal(7, levels[0].Quantity);
        Assert.Equal(itemA, levels[1].ItemId);
        Assert.Equal(3, levels[1].Quantity);

        foreach (var level in levels)
        {
            var name = db.Warehouses.Single(w => w.Id == warehouseId).Name;
            Assert.Equal(name, level.WarehouseName);
        }

        Assert.Equal("SKU-RB", levels[0].ItemCode);
        Assert.Equal("Товар Б", levels[0].ItemName);
        Assert.Equal("SKU-RA", levels[1].ItemCode);
        Assert.Equal("Товар А", levels[1].ItemName);
    }

    [Fact]
    public async Task GetStockLevels_MissingCatalogEntry_DegradesToEmDash()
    {
        var itemId = Interlocked.Increment(ref _readItemIdCounter);
        // Empty catalog: the retired read model's display contract degrades
        // to "—", never "" or an exception.
        var (service, db) = CreateService(new StubCatalogReader());

        var warehouseId = await SeedWarehouseAsync(db, "WH read");
        var stock = new Stock { WarehouseId = warehouseId, ItemId = itemId, Quantity = 1 };
        db.Stocks.Add(stock);
        await db.SaveChangesAsync();

        var levels = await service.GetStockLevelsAsync(warehouseId);
        var level = Assert.Single(levels);

        Assert.Equal("—", level.ItemName);
        Assert.Equal("—", level.ItemCode);
        // StockDto.Id is the Stock row's (opaque) key, not the warehouse id.
        Assert.Equal(stock.Id, level.Id);
    }

    [Fact]
    public async Task GetStockLevels_EmptyWarehouse_ReturnsEmptyList()
    {
        var (service, db) = CreateService(new StubCatalogReader());
        var warehouseId = await SeedWarehouseAsync(db, "WH read");

        // The warehouse exists (no 404) but holds no stock.
        var levels = await service.GetStockLevelsAsync(warehouseId);

        Assert.Empty(levels);
    }

    [Fact]
    public async Task GetMovements_TransferMatchesBothSides_AndUnknownWarehouseIsEmpty()
    {
        var itemId = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(itemId, "SKU-TR", "Товар трансфер", 5m)));

        var sourceId = await SeedWarehouseAsync(db, "WH src");
        var targetId = await SeedWarehouseAsync(db, "WH tgt");
        var emptyId = await SeedWarehouseAsync(db, "WH empty");

        var now = DateTime.UtcNow;
        await SeedMovementAsync(db, sourceId, null, itemId, StockMovementType.Inbound,
            10, now.AddMinutes(-30));
        var transfer = await SeedMovementAsync(db, sourceId, targetId, itemId,
            StockMovementType.Transfer, 3, now.AddMinutes(-20));
        await SeedMovementAsync(db, targetId, null, itemId, StockMovementType.Inbound,
            4, now.AddMinutes(-10));

        // Source side: the inbound + the transfer leg (newest first).
        var bySource = await service.GetMovementsAsync(
            new StockMovementQuery { WarehouseId = sourceId });
        Assert.Equal(2, bySource.TotalCount);
        Assert.Equal(2, bySource.Items.Count);
        Assert.Equal(transfer.Id, bySource.Items[0].Id);
        Assert.Equal(StockMovementType.Transfer, bySource.Items[0].Type);

        // Target side: the later inbound + the transfer leg (newest first);
        // the transfer row carries the target name, the plain row nulls.
        var byTarget = await service.GetMovementsAsync(
            new StockMovementQuery { WarehouseId = targetId });
        Assert.Equal(2, byTarget.TotalCount);
        Assert.Equal(2, byTarget.Items.Count);

        var targetName = db.Warehouses.Single(w => w.Id == targetId).Name;
        var targetInbound = byTarget.Items[0]; // -10min beats the -20min transfer
        Assert.Equal(StockMovementType.Inbound, targetInbound.Type);
        Assert.Null(targetInbound.TargetWarehouseId);
        Assert.Null(targetInbound.TargetWarehouseName);

        var targetTransfer = byTarget.Items[1];
        Assert.Equal(transfer.Id, targetTransfer.Id);
        Assert.Equal(StockMovementType.Transfer, targetTransfer.Type);
        Assert.Equal(targetId, targetTransfer.TargetWarehouseId);
        Assert.Equal(targetName, targetTransfer.TargetWarehouseName);

        // A warehouse with no movements: empty page, real total 0.
        var byEmpty = await service.GetMovementsAsync(
            new StockMovementQuery { WarehouseId = emptyId });
        Assert.Equal(0, byEmpty.TotalCount);
        Assert.Empty(byEmpty.Items);
        Assert.Equal(1, byEmpty.Page);
        Assert.Equal(20, byEmpty.PageSize);
    }

    [Fact]
    public async Task GetMovements_FiltersByType()
    {
        var itemId = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(itemId, "SKU-TF", "Товар фільтр", 5m)));

        var warehouseId = await SeedWarehouseAsync(db, "WH type");
        var otherId = await SeedWarehouseAsync(db, "WH type");

        var now = DateTime.UtcNow;
        await SeedMovementAsync(db, warehouseId, null, itemId,
            StockMovementType.Inbound, 6, now.AddMinutes(-20));
        await SeedMovementAsync(db, warehouseId, otherId, itemId,
            StockMovementType.Transfer, 2, now.AddMinutes(-10));

        var transfers = await service.GetMovementsAsync(
            new StockMovementQuery { WarehouseId = warehouseId, Type = StockMovementType.Transfer });
        Assert.Single(transfers.Items);
        Assert.Equal(StockMovementType.Transfer, transfers.Items[0].Type);
        // TotalCount reflects the filtered set, not the warehouse's full history.
        Assert.Equal(1, transfers.TotalCount);

        var inbound = await service.GetMovementsAsync(
            new StockMovementQuery { WarehouseId = warehouseId, Type = StockMovementType.Inbound });
        Assert.Single(inbound.Items);
        Assert.Equal(StockMovementType.Inbound, inbound.Items[0].Type);
    }

    [Fact]
    public async Task GetMovements_FiltersByUtcDateBounds_IncludingUnspecifiedKind()
    {
        var itemId = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(itemId, "SKU-DT", "Товар дата", 5m)));

        var warehouseId = await SeedWarehouseAsync(db, "WH date");
        var now = DateTime.UtcNow;
        var early = now.AddMinutes(-30);
        var middle = now.AddMinutes(-20);
        var late = now.AddMinutes(-10);

        await SeedMovementAsync(db, warehouseId, null, itemId, StockMovementType.Inbound, 1, early);
        await SeedMovementAsync(db, warehouseId, null, itemId, StockMovementType.Inbound, 2, middle);
        await SeedMovementAsync(db, warehouseId, null, itemId, StockMovementType.Inbound, 3, late);

        // Inclusive UTC bounds around the middle row.
        var window = await service.GetMovementsAsync(new StockMovementQuery
        {
            WarehouseId = warehouseId,
            FromDate = middle.AddMinutes(-1),
            ToDate = middle.AddMinutes(1),
        });
        Assert.Equal(1, window.TotalCount);
        Assert.Equal(2, window.Items[0].Quantity);

        // The frontend date picker sends bare local bounds (no offset): the
        // service treats them as UTC (EnsureUtc) instead of letting Npgsql
        // reject DateTimeKind.Unspecified — same contract as the monolith's
        // GetMovements_DateWithoutTimeZone_DoesNotFail.
        var unspecified = await service.GetMovementsAsync(new StockMovementQuery
        {
            WarehouseId = warehouseId,
            FromDate = DateTime.SpecifyKind(middle.AddMinutes(-1), DateTimeKind.Unspecified),
            ToDate = DateTime.SpecifyKind(middle.AddMinutes(1), DateTimeKind.Unspecified),
        });
        Assert.Equal(window.TotalCount, unspecified.TotalCount);
        Assert.Equal(window.Items.Select(i => i.Id), unspecified.Items.Select(i => i.Id));

        // Bounds beyond the data: nothing matches.
        var future = await service.GetMovementsAsync(new StockMovementQuery
        {
            WarehouseId = warehouseId,
            FromDate = now.AddMinutes(5),
        });
        Assert.Equal(0, future.TotalCount);
        Assert.Empty(future.Items);
    }

    [Fact]
    public async Task GetMovements_OrdersByCreatedAtDesc_ThenIdDesc()
    {
        var itemId = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(itemId, "SKU-ORD", "Товар порядок", 5m)));

        var warehouseId = await SeedWarehouseAsync(db, "WH order");
        var now = DateTime.UtcNow.AddMinutes(-60);

        // Two movements share one timestamp: the Id DESC tie-break decides.
        var older = await SeedMovementAsync(db, warehouseId, null, itemId,
            StockMovementType.Inbound, 1, now);
        var sameTimeA = await SeedMovementAsync(db, warehouseId, null, itemId,
            StockMovementType.Inbound, 2, now.AddMinutes(30));
        var sameTimeB = await SeedMovementAsync(db, warehouseId, null, itemId,
            StockMovementType.Inbound, 3, now.AddMinutes(30));

        var page = await service.GetMovementsAsync(
            new StockMovementQuery { WarehouseId = warehouseId, PageSize = 10 });

        Assert.Equal(3, page.TotalCount);
        Assert.Equal(3, page.Items.Count);
        Assert.Equal(sameTimeB.Id, page.Items[0].Id); // same CreatedAt, higher Id
        Assert.Equal(sameTimeA.Id, page.Items[1].Id);
        Assert.Equal(older.Id, page.Items[2].Id);
    }

    [Fact]
    public async Task GetMovements_ClampsPageAndPageSize()
    {
        var itemId = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(itemId, "SKU-CL", "Товар кламп", 5m)));

        var warehouseId = await SeedWarehouseAsync(db, "WH clamp");
        var now = DateTime.UtcNow;
        for (var i = 0; i < 3; i++)
            await SeedMovementAsync(db, warehouseId, null, itemId,
                StockMovementType.Inbound, i + 1, now.AddMinutes(i));

        // Page < 1 clamps to 1; PageSize < 1 clamps to 1.
        var low = await service.GetMovementsAsync(new StockMovementQuery
        {
            WarehouseId = warehouseId,
            Page = 0,
            PageSize = 0,
        });
        Assert.Equal(1, low.Page);
        Assert.Equal(1, low.PageSize);
        Assert.Single(low.Items);
        Assert.Equal(3, low.TotalCount);

        var negative = await service.GetMovementsAsync(new StockMovementQuery
        {
            WarehouseId = warehouseId,
            Page = -2,
        });
        Assert.Equal(1, negative.Page);

        // PageSize > 100 clamps to 100 (fewer rows than the cap: all of them).
        var huge = await service.GetMovementsAsync(new StockMovementQuery
        {
            WarehouseId = warehouseId,
            PageSize = 1000,
        });
        Assert.Equal(100, huge.PageSize);
        Assert.Equal(3, huge.Items.Count);
    }

    [Fact]
    public async Task GetMovements_PagedResultShape_PageTwoOfTwo()
    {
        var itemId = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(itemId, "SKU-PS", "Товар сторінка", 5m)));

        var warehouseId = await SeedWarehouseAsync(db, "WH page");
        var now = DateTime.UtcNow;
        var first = await SeedMovementAsync(db, warehouseId, null, itemId,
            StockMovementType.Inbound, 1, now.AddMinutes(-2));
        var second = await SeedMovementAsync(db, warehouseId, null, itemId,
            StockMovementType.Inbound, 2, now.AddMinutes(-1));

        var page = await service.GetMovementsAsync(new StockMovementQuery
        {
            WarehouseId = warehouseId,
            Page = 2,
            PageSize = 1,
        });

        // TotalCount is the full filtered count; the page holds the slice.
        Assert.Equal(2, page.TotalCount);
        Assert.Equal(2, page.Page);
        Assert.Equal(1, page.PageSize);
        var item = Assert.Single(page.Items);
        // Newest first, so page 2 (of 2) holds the older row.
        Assert.Equal(first.Id, item.Id);
        Assert.NotEqual(second.Id, item.Id);
    }

    [Fact]
    public async Task GetMovements_MissingItemName_DegradesToEmDash_NamesOtherwiseResolve()
    {
        var knownItem = Interlocked.Increment(ref _readItemIdCounter);
        var unknownItem = Interlocked.Increment(ref _readItemIdCounter);
        var (service, db) = CreateService(new StubCatalogReader(
            new CatalogItemSnapshot(knownItem, "SKU-KN", "Відомий товар", 5m)));

        var sourceId = await SeedWarehouseAsync(db, "WH nm");
        var targetId = await SeedWarehouseAsync(db, "WH nm");
        var now = DateTime.UtcNow;

        await SeedMovementAsync(db, sourceId, null, unknownItem,
            StockMovementType.Inbound, 5, now.AddMinutes(-2));
        await SeedMovementAsync(db, sourceId, targetId, knownItem,
            StockMovementType.Transfer, 2, now.AddMinutes(-1));

        var page = await service.GetMovementsAsync(
            new StockMovementQuery { WarehouseId = sourceId, PageSize = 10 });

        Assert.Equal(2, page.TotalCount);

        var transferRow = page.Items.Single(i => i.Type == StockMovementType.Transfer);
        Assert.Equal("SKU-KN", transferRow.ItemCode);
        Assert.Equal("Відомий товар", transferRow.ItemName);
        var sourceName = db.Warehouses.Single(w => w.Id == sourceId).Name;
        var targetName = db.Warehouses.Single(w => w.Id == targetId).Name;
        Assert.Equal(sourceName, transferRow.SourceWarehouseName);
        Assert.Equal(targetId, transferRow.TargetWarehouseId);
        Assert.Equal(targetName, transferRow.TargetWarehouseName);

        // Item missing from the catalog: "—" display fallback, not "".
        // (The warehouse-name "—" branch is unreachable through the database:
        // movements carry FKs to Warehouses, so a referenced warehouse always
        // exists — the fallback is display-only defence.)
        var unknownRow = page.Items.Single(i => i.Type == StockMovementType.Inbound);
        Assert.Equal("—", unknownRow.ItemName);
        Assert.Equal("—", unknownRow.ItemCode);
        Assert.Null(unknownRow.TargetWarehouseId);
        Assert.Null(unknownRow.TargetWarehouseName);
    }
}