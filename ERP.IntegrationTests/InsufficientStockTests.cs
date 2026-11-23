using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

[Collection("integration")]
public class InsufficientStockTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateOrder_WithoutEnoughStock_Returns409AndRollsBackOrder()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Arrange: own catalog item (unique code — the shared DB holds 12.2's leftovers),
        // own warehouse, 10 units on stock.
        var code = $"TEST-ROLLBACK-{Guid.NewGuid():N}";
        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = code,
                Name = "Rollback test item",
                Type = "Product",
                BasePrice = 50m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var warehouseResponse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"Rollback WH {Guid.NewGuid():N}", location = "Test" });
        warehouseResponse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouseResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stockResponse = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });
        stockResponse.EnsureSuccessStatusCode();

        int ordersBefore;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            ordersBefore = await scope.ServiceProvider
                .GetRequiredService<SalesDbContext>().Orders.CountAsync();
        }

        // Act: order 100 units of 10 available.
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 100 } },
        });

        // Assert: 409, zero new sales rows (rollback), stock untouched.
        Assert.Equal(HttpStatusCode.Conflict, orderResponse.StatusCode);

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var services = assertScope.ServiceProvider;

        Assert.Equal(
            ordersBefore,
            await services.GetRequiredService<SalesDbContext>().Orders.CountAsync());

        var remaining = await services.GetRequiredService<InventoryDbContext>().Stocks
            .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        Assert.Equal(10, remaining.Quantity);
    }
}
