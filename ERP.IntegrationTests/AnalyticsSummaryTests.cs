using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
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

// Stage 16.1: the test container is shared with other classes, so assertions
// are delta-based (baseline → seed → delta), never absolute counts.
// Stage 22, Step 5: /api/analytics/summary now reads the analytics read
// models, so rows seeded straight into the source contexts must be projected
// first - the event handlers never run for direct DbContext writes. Since
// Stage 31 Крок 3 the projector is payload-driven: the seed builds the
// normalized *ProjectionData records from the rows it inserted.
[Collection("integration")]
public class AnalyticsSummaryTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetSummary_CountsProjectedRows()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var before = await client.GetFromJsonAsync<JsonElement>("/api/analytics/summary");

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            var tag = Guid.NewGuid().ToString("N");

            var items = new[]
            {
                new CoreItem { Code = $"SKU-AN-{tag}-1", Name = "Analytics item 1", Type = "Product", BasePrice = 10m },
                new CoreItem { Code = $"SKU-AN-{tag}-2", Name = "Analytics item 2", Type = "Product", BasePrice = 20m },
            };
            var warehouse = new Warehouse { Name = $"Analytics WH {tag}", Location = "Test" };
            var orders = new[]
            {
                // Counts: active and created this month.
                new Order { Status = OrderStatus.Pending, TotalAmount = 100m, CreatedAt = DateTime.UtcNow },
                // Cancelled this month: must not count.
                new Order { Status = OrderStatus.Cancelled, TotalAmount = 200m, CreatedAt = DateTime.UtcNow },
                // Active but old: must not count.
                new Order { Status = OrderStatus.Paid, TotalAmount = 300m, CreatedAt = new DateTime(2020, 1, 15, 0, 0, 0, DateTimeKind.Utc) },
            };

            var coreDb = services.GetRequiredService<CoreDbContext>();
            coreDb.Items.AddRange(items);
            services.GetRequiredService<InventoryDbContext>().Warehouses.Add(warehouse);
            var salesDb = services.GetRequiredService<SalesDbContext>();
            salesDb.Orders.AddRange(orders);

            await coreDb.SaveChangesAsync();
            await services.GetRequiredService<InventoryDbContext>().SaveChangesAsync();
            await salesDb.SaveChangesAsync();

            var projector = services.GetRequiredService<IReadModelProjector>();
            foreach (var item in items)
            {
                await projector.ProjectItemAsync(new ItemProjectionData(
                    item.Id, item.Code, item.Name, item.BasePrice));
            }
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

        var after = await client.GetFromJsonAsync<JsonElement>("/api/analytics/summary");

        Assert.Equal(2, after.GetProperty("itemsCount").GetInt32() - before.GetProperty("itemsCount").GetInt32());
        Assert.Equal(1, after.GetProperty("warehousesCount").GetInt32() - before.GetProperty("warehousesCount").GetInt32());
        Assert.Equal(1, after.GetProperty("activeOrdersThisMonth").GetInt32() - before.GetProperty("activeOrdersThisMonth").GetInt32());
    }

    [Fact]
    public async Task GetSummary_Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/api/analytics/summary");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
