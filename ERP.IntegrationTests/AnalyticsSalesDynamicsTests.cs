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

// Stage 24, Step 2: /api/analytics/sales-dynamics reads the analytics read
// models, so rows seeded into Sales are projected first. The test container is
// shared with every other class, so assertions are delta-based and use a month
// no other suite seeds into. Since Stage 31 Крок 3 the projector is
// payload-driven: the seed builds the normalized *ProjectionData records from
// the rows it inserted.
[Collection("integration")]
public class AnalyticsSalesDynamicsTests(TestFixture fixture)
{
    private const string FebruaryWindow = "from=2019-02-01&to=2019-02-28";
    private static readonly DateTime FebruaryDay =
        new(2019, 2, 15, 10, 0, 0, DateTimeKind.Utc);

    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetSalesDynamics_GroupsByDay_AndSkipsCancelledOrders()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var before = await GetBucketsAsync(client, $"{FebruaryWindow}&groupBy=day");

        await SeedAsync(
            (OrderStatus.Pending, 120m, FebruaryDay),
            (OrderStatus.Paid, 80m, FebruaryDay.AddHours(3)),
            (OrderStatus.Cancelled, 500m, FebruaryDay),
            (OrderStatus.Shipped, 40m, FebruaryDay.AddDays(1)));

        var after = await GetBucketsAsync(client, $"{FebruaryWindow}&groupBy=day");

        var firstDay = Delta(before, after, "2019-02-15");
        Assert.Equal(2, firstDay.Orders);
        Assert.Equal(200m, firstDay.Revenue);

        var secondDay = Delta(before, after, "2019-02-16");
        Assert.Equal(1, secondDay.Orders);
        Assert.Equal(40m, secondDay.Revenue);
    }

    [Fact]
    public async Task GetSalesDynamics_GroupsByMonth_ByDefaultUsesDayBuckets()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var before = await GetBucketsAsync(client, $"{FebruaryWindow}&groupBy=month");

        await SeedAsync(
            (OrderStatus.Pending, 120m, FebruaryDay),
            (OrderStatus.Paid, 80m, FebruaryDay),
            (OrderStatus.Cancelled, 500m, FebruaryDay),
            (OrderStatus.Shipped, 40m, FebruaryDay.AddDays(1)));

        var after = await GetBucketsAsync(client, $"{FebruaryWindow}&groupBy=month");
        var month = Delta(before, after, "2019-02");
        Assert.Equal(3, month.Orders);
        Assert.Equal(240m, month.Revenue);

        // No groupBy means "day", so the same window yields date labels.
        var defaultGrouping = await GetBucketsAsync(client, FebruaryWindow);
        Assert.Contains("2019-02-15", defaultGrouping.Keys);
    }

    [Fact]
    public async Task GetSalesDynamics_DateOnlyTo_IncludesTheWholeDay()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var window = "from=2019-03-20&to=2019-03-20";
        var before = await GetBucketsAsync(client, $"{window}&groupBy=day");

        // 23:30 UTC: only counted when the bare "to" date is widened to the
        // end of that day.
        await SeedAsync(
            (OrderStatus.Paid, 70m, new DateTime(2019, 3, 20, 23, 30, 0, DateTimeKind.Utc)));

        var after = await GetBucketsAsync(client, $"{window}&groupBy=day");
        var bucket = Delta(before, after, "2019-03-20");
        Assert.Equal(1, bucket.Orders);
        Assert.Equal(70m, bucket.Revenue);
    }

    [Fact]
    public async Task GetSalesDynamics_NoOrders_ReturnsEmptyList()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var buckets = await GetBucketsAsync(
            client, "from=1970-01-01&to=1970-01-02&groupBy=day");

        Assert.Empty(buckets);
    }

    [Fact]
    public async Task GetSalesDynamics_UnknownGrouping_Returns400()
    {
        var client = _fixture.Client;
        await LoginAsManagerAsync(client);

        var response = await client.GetAsync(
            "/api/analytics/sales-dynamics?from=2019-02-01&to=2019-02-28&groupBy=week");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetSalesDynamics_Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/api/analytics/sales-dynamics");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task LoginAsManagerAsync(HttpClient client)
        => client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await _fixture.LoginAsManagerAsync());

    private static async Task<Dictionary<string, (int Orders, decimal Revenue)>> GetBucketsAsync(
        HttpClient client, string query)
    {
        var rows = await client.GetFromJsonAsync<JsonElement>(
            $"/api/analytics/sales-dynamics?{query}");

        return rows.EnumerateArray().ToDictionary(
            row => row.GetProperty("period").GetString()!,
            row => (
                row.GetProperty("ordersCount").GetInt32(),
                row.GetProperty("revenue").GetDecimal()));
    }

    private static (int Orders, decimal Revenue) Delta(
        Dictionary<string, (int Orders, decimal Revenue)> before,
        Dictionary<string, (int Orders, decimal Revenue)> after,
        string period)
    {
        before.TryGetValue(period, out var old);
        after.TryGetValue(period, out var current);
        return (current.Orders - old.Orders, current.Revenue - old.Revenue);
    }

    private async Task SeedAsync(params (OrderStatus Status, decimal Amount, DateTime CreatedAt)[] rows)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var tag = ReadModelTestSupport.NewTag();

        var warehouse = new Warehouse { Name = $"WH-chart-{tag}", Location = "Тест" };
        var inventoryDb = services.GetRequiredService<InventoryDbContext>();
        inventoryDb.Warehouses.Add(warehouse);
        await inventoryDb.SaveChangesAsync();

        var salesDb = services.GetRequiredService<SalesDbContext>();
        var orders = rows
            .Select(row => new Order
            {
                Status = row.Status,
                TotalAmount = row.Amount,
                CreatedAt = row.CreatedAt,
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
    }
}
