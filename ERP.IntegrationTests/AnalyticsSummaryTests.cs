using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 16.1: the test container is shared with other classes, so assertions
// are delta-based (baseline → seed → delta), never absolute counts.
[Collection("integration")]
public class AnalyticsSummaryTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetSummary_CountsSeededRows()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var before = await client.GetFromJsonAsync<JsonElement>("/api/analytics/summary");

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var services = scope.ServiceProvider;
            var tag = Guid.NewGuid().ToString("N");

            services.GetRequiredService<CoreDbContext>().Items.AddRange(
                new CoreItem { Code = $"SKU-AN-{tag}-1", Name = "Analytics item 1", Type = "Product", BasePrice = 10m },
                new CoreItem { Code = $"SKU-AN-{tag}-2", Name = "Analytics item 2", Type = "Product", BasePrice = 20m });
            services.GetRequiredService<InventoryDbContext>().Warehouses.Add(
                new Warehouse { Name = $"Analytics WH {tag}", Location = "Test" });
            services.GetRequiredService<SalesDbContext>().Orders.AddRange(
                // Counts: active and created this month.
                new Order { Status = OrderStatus.Pending, TotalAmount = 100m, CreatedAt = DateTime.UtcNow },
                // Cancelled this month: must not count.
                new Order { Status = OrderStatus.Cancelled, TotalAmount = 200m, CreatedAt = DateTime.UtcNow },
                // Active but old: must not count.
                new Order { Status = OrderStatus.Paid, TotalAmount = 300m, CreatedAt = new DateTime(2020, 1, 15, 0, 0, 0, DateTimeKind.Utc) });
            await services.GetRequiredService<CoreDbContext>().SaveChangesAsync();
            await services.GetRequiredService<InventoryDbContext>().SaveChangesAsync();
            await services.GetRequiredService<SalesDbContext>().SaveChangesAsync();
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
