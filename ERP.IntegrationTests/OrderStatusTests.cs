using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

[Collection("integration")]
public class OrderStatusTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task PatchStatus_AsManager_UpdatesStatus()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Arrange: own order row (direct insert — status change touches no stock).
        int orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            var order = new Order { UserId = 1, Subtotal = 100m, TotalAmount = 100m };
            sales.Orders.Add(order);
            await sales.SaveChangesAsync();
            orderId = order.Id;
        }

        // Act: Pending (0) -> Paid (1).
        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 });

        // Assert: 200 with the new numeric status, visible on re-fetch too.
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, body.GetProperty("status").GetInt32());

        var refetch = await client.GetFromJsonAsync<JsonElement>($"/api/orders/{orderId}");
        Assert.Equal(1, refetch.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task PatchStatus_Shipped_StampsShippedAt()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Arrange: own order row moved Pending (0) -> Paid (1).
        int orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            var order = new Order { UserId = 1, Subtotal = 100m, TotalAmount = 100m };
            sales.Orders.Add(order);
            await sales.SaveChangesAsync();
            orderId = order.Id;
        }

        var paid = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 });
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);

        // Act: Paid -> Shipped (2) stamps the dispatch time (Stage 28 Крок 4).
        var ship = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 2 });

        Assert.Equal(HttpStatusCode.OK, ship.StatusCode);
        var body = await ship.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("status").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("shippedAt").ValueKind);
    }

    [Fact]
    public async Task PatchStatus_ShippedRepeat_IsNoOpAndKeepsShippedAt()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        int orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var sales = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            var order = new Order { UserId = 1, Subtotal = 100m, TotalAmount = 100m };
            sales.Orders.Add(order);
            await sales.SaveChangesAsync();
            orderId = order.Id;
        }

        await client.PatchAsJsonAsync($"/api/orders/{orderId}/status", new { status = 1 });
        var ship = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 2 });
        var first = await ship.Content.ReadFromJsonAsync<JsonElement>();
        var firstShippedAt = first.GetProperty("shippedAt").GetString();

        // Act: repeating the same status must not move the stamp.
        var repeat = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 2 });

        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        var repeatBody = await repeat.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, repeatBody.GetProperty("status").GetInt32());
        Assert.Equal(firstShippedAt, repeatBody.GetProperty("shippedAt").GetString());
    }

    [Fact]
    public async Task PatchStatus_UnknownStatus_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var patch = await client.PatchAsJsonAsync("/api/orders/1/status", new { status = 99 });

        Assert.Equal(HttpStatusCode.BadRequest, patch.StatusCode);
    }

    [Fact]
    public async Task PatchStatus_UnknownId_Returns404()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var patch = await client.PatchAsJsonAsync("/api/orders/999999/status", new { status = 1 });

        Assert.Equal(HttpStatusCode.NotFound, patch.StatusCode);
    }

    [Fact]
    public async Task PatchStatus_AsWarehouseWorker_Returns403()
    {
        var client = _fixture.Client;
        var token = await LoginAsWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var patch = await client.PatchAsJsonAsync("/api/orders/1/status", new { status = 1 });

        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);
    }

    [Fact]
    public async Task CancelPendingOrder_ReturnsStockWithoutRefundFlag()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 10 on stock, order 3 → 7 left.
        var (orderId, warehouseId, itemId) = await CreateStockedOrderAsync(client, 10, 3);
        Assert.Equal(7, await StockOfAsync(warehouseId, itemId));

        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 3 }); // Cancelled

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, body.GetProperty("status").GetInt32());
        Assert.False(body.GetProperty("refundRequired").GetBoolean());
        Assert.Equal(10, await StockOfAsync(warehouseId, itemId));

        // Journal (Stage 15.2): the cancel compensation leaves one Inbound row
        // attributed to the order (the sale itself logged one Outbound row;
        // the initial receive logged an Inbound row under the manager's name).
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var movements = scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements
                .Where(m => m.SourceWarehouseId == warehouseId && m.ItemId == itemId)
                .ToList();
            var returned = Assert.Single(movements,
                m => m.Type == StockMovementType.Inbound
                    && m.CreatedBy == $"Замовлення #{orderId}");
            Assert.Equal(3, returned.Quantity);
            Assert.Single(movements, m => m.Type == StockMovementType.Outbound);
        }
    }

    [Fact]
    public async Task CancelPaidOrder_SetsRefundFlagAndReturnsStock()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var (orderId, warehouseId, itemId) = await CreateStockedOrderAsync(client, 10, 3);

        var paid = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 }); // Paid
        paid.EnsureSuccessStatusCode();

        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 3 }); // Cancelled

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("refundRequired").GetBoolean());
        Assert.Equal(10, await StockOfAsync(warehouseId, itemId));
    }

    [Fact]
    public async Task CancelTwice_RestoresStockOnce()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var (orderId, warehouseId, itemId) = await CreateStockedOrderAsync(client, 10, 3);

        var first = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 3 });
        var second = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 3 });

        // Idempotent no-op: both 200, stock back exactly once.
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(10, await StockOfAsync(warehouseId, itemId));
    }

    [Fact]
    public async Task CancelShippedOrder_Returns409AndKeepsStock()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var (orderId, warehouseId, itemId) = await CreateStockedOrderAsync(client, 10, 3);

        var paid = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 }); // Paid
        paid.EnsureSuccessStatusCode();

        var shipped = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 2 }); // Shipped
        shipped.EnsureSuccessStatusCode();

        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 3 }); // Cancelled

        Assert.Equal(HttpStatusCode.Conflict, patch.StatusCode);
        Assert.Equal(7, await StockOfAsync(warehouseId, itemId));
    }

    [Fact]
    public async Task ReopenCancelledOrder_Returns409()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var (orderId, _, _) = await CreateStockedOrderAsync(client, 10, 3);

        var cancelled = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 3 });
        cancelled.EnsureSuccessStatusCode();

        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 }); // Paid

        Assert.Equal(HttpStatusCode.Conflict, patch.StatusCode);
    }

    private async Task<(int orderId, int warehouseId, int itemId)> CreateStockedOrderAsync(
        HttpClient client, int stockQty, int orderQty)
    {
        var code = $"TEST-CANCEL-{Guid.NewGuid():N}";
        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = code,
                Name = "Cancel test item",
                Type = "Product",
                BasePrice = 100m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var warehouseResponse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"Cancel WH {Guid.NewGuid():N}", location = "Test" });
        warehouseResponse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouseResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stockResponse = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = stockQty });
        stockResponse.EnsureSuccessStatusCode();

        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderResponse = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = orderQty } },
        });
        orderResponse.EnsureSuccessStatusCode();
        var orderId = (await orderResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        return (orderId, warehouseId, itemId);
    }

    private async Task<int> StockOfAsync(int warehouseId, int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var stock = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Stocks
            .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        return stock.Quantity;
    }

    private async Task<string> LoginAsWorkerAsync()
    {
        var client = _fixture.Client;
        var email = $"worker-{Guid.NewGuid():N}@erp.local";
        const string password = ReadModelTestSupport.TestPassword;

        var register = await client.PostAsJsonAsync("/api/auth/register", new
        {
            firstName = "Тест",
            lastName = "Комірник",
            email,
            password,
            role = 2, // WarehouseWorker
        });
        register.EnsureSuccessStatusCode();
        await _fixture.ActivateUserAsync(email);

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        login.EnsureSuccessStatusCode();

        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("token").GetString()!;
    }
}
