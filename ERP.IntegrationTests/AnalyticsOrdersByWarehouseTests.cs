using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Analytics.Projections;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.Extensions.DependencyInjection;

// Stage 31 Крок 3: the read models own their order-status enum mirror; the
// seeded Sales rows carry the Sales one (identical values).
using AnalyticsOrderStatus = ERP.Modules.Analytics.Entities.OrderStatus;

namespace ERP.IntegrationTests;

// Stage 24, Step 2: /api/analytics/orders-by-warehouse aggregates the analytics
// order read models. Rows are seeded per test warehouse with a unique name, so
// the shared container never makes the assertion ambiguous. Since Stage 31
// Крок 3 the projector is payload-driven: the seed builds the normalized
// *ProjectionData records from the rows it inserted.
[Collection("integration")]
public class AnalyticsOrdersByWarehouseTests(TestFixture fixture)
{
    private const string FebruaryWindow = "from=2019-02-01&to=2019-02-28";
    private static readonly DateTime FebruaryDay =
        new(2019, 2, 15, 12, 0, 0, DateTimeKind.Utc);

    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetOrdersByWarehouse_GroupsByWarehouse_AndSkipsCancelledOrders()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var (warehouseId, warehouseName) = await SeedAsync(
            (OrderStatus.Pending, 100m),
            (OrderStatus.Paid, 200m),
            (OrderStatus.Cancelled, 999m));

        var rows = await GetRowsAsync(client);
        var mine = Assert.Single(rows, row => row.GetProperty("warehouseName").GetString() == warehouseName);

        Assert.Equal(warehouseId, mine.GetProperty("warehouseId").GetInt32());
        Assert.Equal(2, mine.GetProperty("orderCount").GetInt32());
        Assert.Equal(300m, mine.GetProperty("revenue").GetDecimal());
    }

    [Fact]
    public async Task GetOrdersByWarehouse_OrdersByCountDescending()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        await SeedAsync((OrderStatus.Paid, 10m), (OrderStatus.Paid, 20m), (OrderStatus.Paid, 30m));

        var counts = (await GetRowsAsync(client))
            .Select(row => row.GetProperty("orderCount").GetInt32())
            .ToList();

        Assert.NotEmpty(counts);
        Assert.Equal(counts.OrderByDescending(count => count), counts);
    }

    [Fact]
    public async Task GetOrdersByWarehouse_NoOrders_ReturnsEmptyList()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var response = await client.GetAsync(
            "/api/analytics/orders-by-warehouse?from=1970-01-01&to=1970-01-02");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rows = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(rows.EnumerateArray());
    }

    [Fact]
    public async Task GetOrdersByWarehouse_FromAfterTo_Returns400()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var response = await client.GetAsync(
            "/api/analytics/orders-by-warehouse?from=2019-03-01&to=2019-02-01");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetOrdersByWarehouse_Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/api/analytics/orders-by-warehouse");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task LoginAsManagerAsync(HttpClient client)
        => client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await _fixture.LoginAsManagerAsync());

    private static async Task<List<JsonElement>> GetRowsAsync(HttpClient client)
    {
        var payload = await client.GetFromJsonAsync<JsonElement>(
            $"/api/analytics/orders-by-warehouse?{FebruaryWindow}");
        return payload.EnumerateArray().ToList();
    }

    private async Task<(int WarehouseId, string WarehouseName)> SeedAsync(
        params (OrderStatus Status, decimal Amount)[] rows)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var tag = ReadModelTestSupport.NewTag();

        var warehouse = new Warehouse { Name = $"WH-byw-{tag}", Location = "Тест" };
        var inventoryDb = services.GetRequiredService<InventoryDbContext>();
        inventoryDb.Warehouses.Add(warehouse);
        await inventoryDb.SaveChangesAsync();

        var salesDb = services.GetRequiredService<SalesDbContext>();
        var orders = rows
            .Select(row => new Order
            {
                Status = row.Status,
                TotalAmount = row.Amount,
                CreatedAt = FebruaryDay,
                WarehouseId = warehouse.Id,
            })
            .ToList();
        salesDb.Orders.AddRange(orders);
        await salesDb.SaveChangesAsync();

        var projector = services.GetRequiredService<IReadModelProjector>();
        await projector.ProjectWarehouseAsync(new WarehouseProjectionData(
            warehouse.Id, warehouse.Name, warehouse.Location, Deleted: false));
        foreach (var order in orders)
        {
            await projector.ProjectOrderAsync(new OrderProjectionData(
                order.Id,
                order.UserId,
                order.CustomerId,
                order.CustomerName ?? string.Empty,
                order.CustomerPhone ?? string.Empty,
                (AnalyticsOrderStatus)(int)order.Status,
                order.WarehouseId ?? 0,
                order.TotalAmount,
                ItemsCount: 0,
                order.CreatedAt));
        }

        return (warehouse.Id, warehouse.Name);
    }
}
