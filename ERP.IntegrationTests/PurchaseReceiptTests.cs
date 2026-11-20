using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 20.4: receiving a purchase order posts inbound stock movements via
// PurchaseOrderReceivedEvent, idempotently per document (Reference = PO-{id}).
// Shared container: every test uses its own warehouse/item/supplier and scopes
// assertions to that warehouse + reference, never absolute counts.
[Collection("integration")]
public class PurchaseReceiptTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Receive_AddsStockAndInboundMovementWithReference()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH RCV {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RCV-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RCV-{tag}", $"Товар {tag}");
        await SetPriceAsync(client, supplierId, itemId, 7.5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 3 });
        var id = order.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{id}/order", null)).EnsureSuccessStatusCode();

        var receive = await client.PostAsync($"/api/purchasing/orders/{id}/receive", null);
        Assert.Equal(HttpStatusCode.OK, receive.StatusCode);
        var received = await receive.Content.ReadFromJsonAsync<JsonElement>();
        Assert.NotEqual(JsonValueKind.Null, received.GetProperty("receivedAt").ValueKind);

        var stocks = await client.GetFromJsonAsync<JsonElement>($"/api/stocks/{warehouseId}");
        var stock = stocks.EnumerateArray()
            .Single(s => s.GetProperty("itemId").GetInt32() == itemId);
        Assert.Equal(3, stock.GetProperty("quantity").GetInt32());

        var movements = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&type=Inbound");
        var movement = movements.GetProperty("items").EnumerateArray()
            .Single(m => m.GetProperty("reference").GetString() == $"PO-{id}");
        Assert.Equal(itemId, movement.GetProperty("itemId").GetInt32());
        Assert.Equal(3, movement.GetProperty("quantity").GetInt32());
        Assert.Equal("Тест Менеджер", movement.GetProperty("createdBy").GetString());
        Assert.Equal(warehouseId, movement.GetProperty("sourceWarehouseId").GetInt32());
        Assert.Equal(JsonValueKind.Null, movement.GetProperty("targetWarehouseId").ValueKind);
    }

    [Fact]
    public async Task ReceiveTwice_DoesNotDuplicateStockOrMovements()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH RCV {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RCV-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RCV-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 4 });
        var id = order.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{id}/order", null)).EnsureSuccessStatusCode();

        (await client.PostAsync($"/api/purchasing/orders/{id}/receive", null)).EnsureSuccessStatusCode();
        var second = await client.PostAsync($"/api/purchasing/orders/{id}/receive", null);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);

        var stocks = await client.GetFromJsonAsync<JsonElement>($"/api/stocks/{warehouseId}");
        Assert.Equal(4, stocks.EnumerateArray()
            .Single(s => s.GetProperty("itemId").GetInt32() == itemId)
            .GetProperty("quantity").GetInt32());

        var movements = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&type=Inbound");
        Assert.Single(movements.GetProperty("items").EnumerateArray(),
            m => m.GetProperty("reference").GetString() == $"PO-{id}");
    }

    [Fact]
    public async Task Repost_DoesNotDuplicateMovements()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH RCV {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RCV-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RCV-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 2 });
        var id = order.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{id}/order", null)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/purchasing/orders/{id}/receive", null)).EnsureSuccessStatusCode();

        // /repost is Admin-only, so switch tokens.
        var adminToken = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var repost = await client.PostAsync($"/api/purchasing/orders/{id}/repost", null);
        Assert.Equal(HttpStatusCode.OK, repost.StatusCode);

        var stocks = await client.GetFromJsonAsync<JsonElement>($"/api/stocks/{warehouseId}");
        Assert.Equal(2, stocks.EnumerateArray()
            .Single(s => s.GetProperty("itemId").GetInt32() == itemId)
            .GetProperty("quantity").GetInt32());

        var movements = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&type=Inbound");
        Assert.Single(movements.GetProperty("items").EnumerateArray(),
            m => m.GetProperty("reference").GetString() == $"PO-{id}");
    }

    [Fact]
    public async Task Repost_OnDraft_Returns400()
    {
        var client = _fixture.Client;
        var adminToken = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH RCV {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RCV-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RCV-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 1 });
        var id = order.GetProperty("id").GetInt32();

        var repost = await client.PostAsync($"/api/purchasing/orders/{id}/repost", null);
        Assert.Equal(HttpStatusCode.BadRequest, repost.StatusCode);
    }

    [Fact]
    public async Task Receive_Draft_Returns409()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH RCV {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RCV-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RCV-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 1 });
        var id = order.GetProperty("id").GetInt32();

        var receive = await client.PostAsync($"/api/purchasing/orders/{id}/receive", null);
        Assert.Equal(HttpStatusCode.Conflict, receive.StatusCode);
    }

    [Fact]
    public async Task Receive_UnknownOrder_Returns404()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var receive = await client.PostAsync("/api/purchasing/orders/999999/receive", null);
        Assert.Equal(HttpStatusCode.NotFound, receive.StatusCode);
    }

    [Fact]
    public async Task CancelOrdered_CreatesNoMovementsOrStock()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH RCV {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RCV-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RCV-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 3 });
        var id = order.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{id}/order", null)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/purchasing/orders/{id}/cancel", null)).EnsureSuccessStatusCode();

        var movements = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}");
        Assert.DoesNotContain(movements.GetProperty("items").EnumerateArray(),
            m => m.GetProperty("reference").GetString() == $"PO-{id}");

        var stocks = await client.GetFromJsonAsync<JsonElement>($"/api/stocks/{warehouseId}");
        Assert.DoesNotContain(stocks.EnumerateArray(),
            s => s.GetProperty("itemId").GetInt32() == itemId);
    }

    [Fact]
    public async Task WarehouseWorker_Receive_Returns403()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH RCV {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-RCV-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-RCV-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId, new { itemId, quantity = 1 });
        var id = order.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{id}/order", null)).EnsureSuccessStatusCode();

        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var receive = await client.PostAsync($"/api/purchasing/orders/{id}/receive", null);
        Assert.Equal(HttpStatusCode.Forbidden, receive.StatusCode);
    }

    [Fact]
    public async Task Anonymous_Receive_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var receive = await client.PostAsync("/api/purchasing/orders/1/receive", null);
        Assert.Equal(HttpStatusCode.Unauthorized, receive.StatusCode);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];

    private static async Task<JsonElement> CreateOrderAsync(
        HttpClient client, int supplierId, int warehouseId, params object[] items)
    {
        var response = await client.PostAsJsonAsync("/api/purchasing/orders", new
        {
            supplierId,
            warehouseId,
            notes = "Тестове отримання",
            items,
        });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<int> CreateSupplierAsync(
        HttpClient client, string code, string name, string currency = "UAH")
    {
        var response = await client.PostAsJsonAsync("/api/purchasing/suppliers", new
        {
            code,
            name,
            contactPerson = "Іван Петренко",
            email = "buyer@example.com",
            phone = "+380441234567",
            address = "Київ",
            paymentTermsDays = 14,
            deliveryTerms = "Нова Пошта",
            minOrderAmount = 1000m,
            currency,
            leadTimeDays = 5,
            notes = "Тест",
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateItemAsync(HttpClient client, string code, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code, name, basePrice = 10m });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateWarehouseAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name, location = "Львів" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task SetPriceAsync(
        HttpClient client, int supplierId, int itemId, decimal unitCost, int minOrderQuantity = 1)
    {
        var response = await client.PutAsJsonAsync(
            $"/api/purchasing/suppliers/{supplierId}/items/{itemId}",
            new { unitCost, minOrderQuantity });
        response.EnsureSuccessStatusCode();
    }
}
