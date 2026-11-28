using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.3: Sales prices orders through ICustomerDirectory. Covers the
// name/phone snapshot, the status rule, request validation and the
// ?customerId= filter. Shared container: every row is tagged and assertions
// are delta-based.
[Collection("integration")]
public class CrmSalesOrderTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateOrder_WithCustomer_StoresSnapshotAndBreakdown()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var (itemId, warehouseId) = await SeedStockAsync(price: 150m, quantity: 10);
        var customerName = $"Снапшот {Guid.NewGuid():N}";
        var customerId = await _fixture.CreateCustomerAsync(customerName);

        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 2 } },
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(customerId, body.GetProperty("customerId").GetInt32());
        Assert.Equal(customerName, body.GetProperty("customerName").GetString());
        Assert.Equal(300m, body.GetProperty("subtotal").GetDecimal());
        Assert.Equal(300m, body.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0m, body.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(0, body.GetProperty("pointsRedeemed").GetInt32());

        // The jsonb blob is gone from the contract.
        Assert.False(body.TryGetProperty("customerInfo", out _));

        // ...and the snapshot really is on the row, not just in the response.
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
        var order = await db.Orders
            .AsNoTracking()
            .SingleAsync(o => o.Id == body.GetProperty("id").GetInt32());

        Assert.Equal(customerId, order.CustomerId);
        Assert.Equal(customerName, order.CustomerName);
        Assert.StartsWith("+380", order.CustomerPhone);
        Assert.Equal(order.Subtotal, order.TotalAmount);
    }

    [Fact]
    public async Task CreateOrder_UnknownCustomer_Returns404()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var itemId = await SeedItemAsync(price: 100m);

        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId = 1,
            customerId = 999_999,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_BlockedCustomer_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var itemId = await SeedItemAsync(price: 100m);
        var customerId = await _fixture.CreateCustomerAsync(
            $"Заблокований {Guid.NewGuid():N}", CustomerStatus.Blocked);

        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId = 1,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithoutCustomer_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId = 1,
            customerId = 0,
            redeemPoints = 0,
            items = new[] { new { itemId = 1, quantity = 1 } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_NegativeRedeemPoints_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId = 1,
            customerId = 1,
            redeemPoints = -1,
            items = new[] { new { itemId = 1, quantity = 1 } },
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetOrders_FilteredByCustomerId_ReturnsOnlyThatCustomer()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var (itemId, warehouseId) = await SeedStockAsync(price: 100m, quantity: 20);
        var firstCustomer = await _fixture.CreateCustomerAsync($"Перший {Guid.NewGuid():N}");
        var secondCustomer = await _fixture.CreateCustomerAsync($"Другий {Guid.NewGuid():N}");

        var firstOrderId = await CreateOrderAsync(client, warehouseId, firstCustomer, itemId, 1);
        await CreateOrderAsync(client, warehouseId, secondCustomer, itemId, 2);

        var filtered = await client.GetFromJsonAsync<JsonElement>(
            $"/api/orders?customerId={firstCustomer}");
        var rows = filtered.EnumerateArray().ToList();

        Assert.Single(rows);
        Assert.Equal(firstOrderId, rows[0].GetProperty("id").GetInt32());
        Assert.Equal(firstCustomer, rows[0].GetProperty("customerId").GetInt32());
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static async Task<int> CreateOrderAsync(
        HttpClient client, int warehouseId, int customerId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity } },
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task<int> SeedItemAsync(decimal price)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var item = new CoreItem
        {
            Code = $"CRM-{Guid.NewGuid():N}",
            Name = "CRM order test item",
            Type = "Product",
            BasePrice = price,
        };
        core.Items.Add(item);
        await core.SaveChangesAsync();
        return item.Id;
    }

    private async Task<(int ItemId, int WarehouseId)> SeedStockAsync(decimal price, int quantity)
    {
        var client = _fixture.Client;
        var itemId = await SeedItemAsync(price);

        var warehouse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"CRM WH {Guid.NewGuid():N}", location = "Test" });
        warehouse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stock = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        stock.EnsureSuccessStatusCode();

        return (itemId, warehouseId);
    }
}
