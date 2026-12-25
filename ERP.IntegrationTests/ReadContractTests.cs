using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Sales;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 31 Крок 4: the read contracts (ICatalogReader / IOrderReader /
// IInventoryReader) resolved straight from the shared host DI — the shapes
// Stage 32/34 will serve over HTTP when the modules split. The HTTP suites
// exercise the contracts only indirectly (order pricing, ТТН recipient
// prefill, reorder suggestions); these tests pin the contract semantics
// themselves: null (not an exception) for a missing id, snapshots carrying
// the source data, unknown ids simply absent from batch results, absolute
// stock quantities on re-read.
[Collection("integration")]
public class ReadContractTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids for the "unknown id" lookups: free high ranges (the
    // other suites occupy 700M-781M and 900M+).
    private const int UnknownItemId = 782_000_000;
    private const int UnknownOrderId = 783_000_000;
    private const int StockOnlyItemId = 784_000_000;
    private const int UnknownWarehouseId = 785_000_000;

    [Fact]
    public async Task CatalogReader_ReturnsSnapshot_ForKnownItem_NullForUnknown()
    {
        var code = $"CONTRACT-{Guid.NewGuid():N}";
        const string name = "Контрактний тест каталогу";
        const decimal basePrice = 250m;

        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = code,
                Name = name,
                Type = "Product",
                BasePrice = basePrice,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        try
        {
            using var scope = _fixture.Factory.Services.CreateScope();
            var reader = scope.ServiceProvider.GetRequiredService<ICatalogReader>();

            // A missing item is null — the caller decides between an error
            // (Sales/Purchasing validation) and display degradation.
            Assert.Null(await reader.GetItemAsync(UnknownItemId));

            var snapshot = await reader.GetItemAsync(itemId);
            Assert.NotNull(snapshot);
            Assert.Equal(itemId, snapshot.Id);
            Assert.Equal(code, snapshot.Code);
            Assert.Equal(name, snapshot.Name);
            Assert.Equal(basePrice, snapshot.BasePrice);

            // Batch: known ids return snapshots; unknown ids are simply
            // absent from the result.
            var batch = await reader.GetItemsAsync([itemId, UnknownItemId + 1]);
            var row = Assert.Single(batch);
            Assert.Equal(itemId, row.Id);
            Assert.Equal(code, row.Code);
        }
        finally
        {
            using var scope = _fixture.Factory.Services.CreateScope();
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            await core.Items.Where(i => i.Id == itemId).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task OrderReader_ReturnsSnapshot_ForKnownOrder_NullForUnknown()
    {
        var customerId = await _fixture.CreateCustomerAsync($"Контракт {Guid.NewGuid():N}");
        var orderId = await _fixture.SeedSalesOrderAsync(customerId, 100m);

        try
        {
            // The source of truth for the recipient name (the seed generates
            // it internally).
            var expectedName = await ReadModelTestSupport.WithSalesAsync(
                _fixture,
                db => db.Orders.AsNoTracking()
                    .Where(o => o.Id == orderId)
                    .Select(o => o.CustomerName)
                    .SingleAsync());

            using var scope = _fixture.Factory.Services.CreateScope();
            var reader = scope.ServiceProvider.GetRequiredService<IOrderReader>();

            // A missing order is null — Delivery maps the miss to a 404
            // through its middleware, exactly like the old ISalesService call.
            Assert.Null(await reader.GetOrderSnapshotAsync(UnknownOrderId));

            var snapshot = await reader.GetOrderSnapshotAsync(orderId);
            Assert.NotNull(snapshot);
            Assert.Equal(orderId, snapshot.OrderId);
            // Delivery prefills the shipment recipient from this snapshot.
            Assert.Equal(expectedName, snapshot.CustomerName);
        }
        finally
        {
            using var scope = _fixture.Factory.Services.CreateScope();
            var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            await sales.Orders.Where(o => o.Id == orderId).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task InventoryReader_ReturnsWarehouseAndStockSnapshots_AbsoluteQuantities()
    {
        var warehouseName = $"Склад {Guid.NewGuid():N}";

        int warehouseId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var warehouse = new Warehouse { Name = warehouseName, Location = "Тест" };
            inventory.Warehouses.Add(warehouse);
            await inventory.SaveChangesAsync();
            warehouseId = warehouse.Id;

            // Stocks.ItemId is a plain int (no cross-schema FK) — no catalog
            // item row is needed for the reader contract.
            inventory.Stocks.Add(new Stock
            {
                WarehouseId = warehouseId,
                ItemId = StockOnlyItemId,
                Quantity = 42,
            });
            await inventory.SaveChangesAsync();
        }

        try
        {
            using var scope = _fixture.Factory.Services.CreateScope();
            var reader = scope.ServiceProvider.GetRequiredService<IInventoryReader>();

            // Warehouses: known ids return snapshots (display names +
            // existence validation); unknown ids are absent.
            var warehouses = await reader.GetWarehousesAsync([warehouseId, UnknownWarehouseId + 1]);
            var warehouseRow = Assert.Single(warehouses);
            Assert.Equal(warehouseId, warehouseRow.WarehouseId);
            Assert.Equal(warehouseName, warehouseRow.Name);

            // Stock: absolute quantities for the warehouses x items the
            // caller is interested in; a missing row means zero stock.
            var stock = await reader.GetStockAsync(
                [warehouseId], [StockOnlyItemId, UnknownItemId + 1]);
            var stockRow = Assert.Single(stock);
            Assert.Equal(warehouseId, stockRow.WarehouseId);
            Assert.Equal(StockOnlyItemId, stockRow.ItemId);
            Assert.Equal(42, stockRow.Quantity);

            // A redelivered read re-states the same absolute quantity.
            var again = await reader.GetStockAsync([warehouseId], [StockOnlyItemId]);
            Assert.Equal(42, Assert.Single(again).Quantity);
        }
        finally
        {
            using var scope = _fixture.Factory.Services.CreateScope();
            var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            await inventory.Stocks
                .Where(s => s.WarehouseId == warehouseId)
                .ExecuteDeleteAsync();
            await inventory.Warehouses
                .Where(w => w.Id == warehouseId)
                .ExecuteDeleteAsync();
        }
    }
}
