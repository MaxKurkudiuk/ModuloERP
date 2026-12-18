using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

[Collection("integration")]
public class SuccessfulSaleTests
{
    private readonly TestFixture _fixture;

    public SuccessfulSaleTests(TestFixture fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task CreateOrder_WithAvailableStock_CreatesOrderAndDecrementsStock()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Arrange: catalog item, warehouse, 10 units on stock.
        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = "TEST-001",
                Name = "Test item",
                Type = "Product",
                BasePrice = 100m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var warehouseResponse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"Test WH {Guid.NewGuid():N}", location = "Test" });
        warehouseResponse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouseResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stockResponse = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });
        stockResponse.EnsureSuccessStatusCode();

        // Act: order 3 units.
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 3 } },
        });

        // Assert: 201 (the plan says 200 — the API correctly returns Created),
        // OUR sales row with the right total, and OUR stock down to 7.
        // (Filtered by own ids — the shared container holds other tests' rows.)
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var services = assertScope.ServiceProvider;

        var created = await services.GetRequiredService<SalesDbContext>().Orders
            .Include(o => o.Items)
            .SingleAsync(o => o.Items.Any(i => i.ItemId == itemId));
        Assert.Equal(300m, created.TotalAmount);

        var remaining = await services.GetRequiredService<InventoryDbContext>().Stocks
            .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        Assert.Equal(7, remaining.Quantity);

        // Journal (Stage 15.2): the sale leaves one Outbound row attributed to the order.
        var logged = await services.GetRequiredService<InventoryDbContext>().StockMovements
            .SingleAsync(m => m.SourceWarehouseId == warehouseId
                && m.ItemId == itemId
                && m.Type == StockMovementType.Outbound);
        Assert.Equal(3, logged.Quantity);
        Assert.Equal($"Замовлення #{created.Id}", logged.CreatedBy);
    }

    [Fact]
    public async Task CreateOrder_WithDeliveryPrefill_PersistsProviderAndCost()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Arrange: own catalog item, warehouse and stock (unique codes).
        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"TEST-DLV-{Guid.NewGuid():N}",
                Name = "Test item",
                Type = "Product",
                BasePrice = 100m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var warehouseResponse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"Test WH {Guid.NewGuid():N}", location = "Test" });
        warehouseResponse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouseResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stockResponse = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 5 });
        stockResponse.EnsureSuccessStatusCode();

        // Act: an order with the optional delivery prefill (Stage 28 Крок 5).
        // The provider id comes from the seeded registry row - auto-increment
        // ids are environment-dependent, so no hard-coded literal here.
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 2 } },
            shippingProviderId = providerId,
            deliveryCost = 150.50m,
        });

        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);
        var created = await orderResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(providerId, created.GetProperty("shippingProviderId").GetInt32());
        Assert.Equal(150.50m, created.GetProperty("deliveryCost").GetDecimal());

        // An order without the prefill keeps the defaults: no provider, zero cost.
        var plainResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        Assert.Equal(HttpStatusCode.Created, plainResponse.StatusCode);
        var plain = await plainResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Null, plain.GetProperty("shippingProviderId").ValueKind);
        Assert.Equal(0m, plain.GetProperty("deliveryCost").GetDecimal());

        // The optional prefill is validated only when sent: 0 / negative
        // values are rejected with 400 instead of being stored.
        var badProviderResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
            shippingProviderId = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badProviderResponse.StatusCode);

        var badCostResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
            deliveryCost = -1m,
        });
        Assert.Equal(HttpStatusCode.BadRequest, badCostResponse.StatusCode);
    }
}
