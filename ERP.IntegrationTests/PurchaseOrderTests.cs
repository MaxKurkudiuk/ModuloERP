using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Purchasing.Enums;

namespace ERP.IntegrationTests;

// Stage 20.3: purchase orders — price-list/manual costs, totals, duplicate
// grouping, Draft-only editing and the status machine. Shared container, so
// every row is isolated by a unique SUP-/SKU-PO- tag and assertions are
// delta-based. Stock posting on receive is covered by step 4 tests.
[Collection("integration")]
public class PurchaseOrderTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateDraft_UsesPriceListAndComputesTotals()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}", "USD");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", $"Товар {tag}");
        await SetPriceAsync(client, supplierId, itemId, 12.5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 4 });

        Assert.Equal((int)PurchaseOrderStatus.Draft, order.GetProperty("status").GetInt32());
        Assert.Equal((int)PurchaseOrderSource.Manual, order.GetProperty("source").GetInt32());
        Assert.Equal("USD", order.GetProperty("currency").GetString());
        Assert.Equal(50m, order.GetProperty("subtotal").GetDecimal());
        Assert.Equal(50m, order.GetProperty("totalAmount").GetDecimal());
        Assert.Equal($"Постачальник {tag}", order.GetProperty("supplierName").GetString());
        Assert.Matches(@"^PO-\d{4}-\d{6}$", order.GetProperty("number").GetString()!);

        var line = order.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(itemId, line.GetProperty("itemId").GetInt32());
        Assert.Equal($"SKU-PO-{tag}", line.GetProperty("itemCode").GetString());
        Assert.Equal($"Товар {tag}", line.GetProperty("itemName").GetString());
        Assert.Equal(4, line.GetProperty("quantity").GetInt32());
        Assert.Equal(12.5m, line.GetProperty("unitCost").GetDecimal());
        Assert.Equal(50m, line.GetProperty("lineTotal").GetDecimal());
    }

    [Fact]
    public async Task CreateDraft_ExplicitCostOverridesPriceList()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 12.5m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 2, unitCost = 9.99m });

        Assert.Equal(19.98m, order.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(9.99m, order.GetProperty("items").EnumerateArray()
            .Single().GetProperty("unitCost").GetDecimal());
    }

    [Fact]
    public async Task CreateDraft_GroupsDuplicateItems()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 10m);

        var order = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 2 },
            new { itemId, quantity = 3 });

        var lines = order.GetProperty("items").EnumerateArray().ToList();
        Assert.Single(lines);
        Assert.Equal(5, lines[0].GetProperty("quantity").GetInt32());
        Assert.Equal(50m, order.GetProperty("totalAmount").GetDecimal());
    }

    [Fact]
    public async Task CreateDraft_WithoutAnyPrice_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Без прайсу");

        var response = await client.PostAsJsonAsync(
            "/api/purchasing/orders", OrderPayload(supplierId, warehouseId, new { itemId, quantity = 1 }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UpdateDraft_ReplacesLinesAndRecomputes()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var firstItemId = await CreateItemAsync(client, $"SKU-PO-A-{tag}", "Перший");
        var secondItemId = await CreateItemAsync(client, $"SKU-PO-B-{tag}", "Другий");
        await SetPriceAsync(client, supplierId, firstItemId, 10m);

        var created = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId = firstItemId, quantity = 1 });
        var id = created.GetProperty("id").GetInt32();
        var number = created.GetProperty("number").GetString();

        var update = await client.PutAsJsonAsync(
            $"/api/purchasing/orders/{id}",
            OrderPayload(supplierId, warehouseId, new { itemId = secondItemId, quantity = 3, unitCost = 4m }));

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var body = await update.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(number, body.GetProperty("number").GetString());
        Assert.Equal(12m, body.GetProperty("totalAmount").GetDecimal());
        var line = body.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(secondItemId, line.GetProperty("itemId").GetInt32());
        Assert.Equal(3, line.GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task UpdateAfterOrdered_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 10m);

        var created = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 1 });
        var id = created.GetProperty("id").GetInt32();

        var order = await client.PostAsync($"/api/purchasing/orders/{id}/order", null);
        Assert.Equal(HttpStatusCode.OK, order.StatusCode);

        var update = await client.PutAsJsonAsync(
            $"/api/purchasing/orders/{id}",
            OrderPayload(supplierId, warehouseId, new { itemId, quantity = 2 }));

        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
    }

    [Fact]
    public async Task OrderThenReceive_SetsTimestampsAndIsIdempotent()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 10m);

        var created = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 2 });
        var id = created.GetProperty("id").GetInt32();

        var order = await client.PostAsync($"/api/purchasing/orders/{id}/order", null);
        Assert.Equal(HttpStatusCode.OK, order.StatusCode);
        var ordered = await order.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)PurchaseOrderStatus.Ordered, ordered.GetProperty("status").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, ordered.GetProperty("orderedAt").ValueKind);

        var receive = await client.PostAsync($"/api/purchasing/orders/{id}/receive", null);
        Assert.Equal(HttpStatusCode.OK, receive.StatusCode);
        var received = await receive.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)PurchaseOrderStatus.Received, received.GetProperty("status").GetInt32());
        var receivedAt = received.GetProperty("receivedAt").GetString();
        Assert.NotNull(receivedAt);

        // Repeating the transition is an idempotent no-op.
        var again = await client.PostAsync($"/api/purchasing/orders/{id}/receive", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var repeated = await again.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)PurchaseOrderStatus.Received, repeated.GetProperty("status").GetInt32());
        Assert.Equal(receivedAt, repeated.GetProperty("receivedAt").GetString());
    }

    [Fact]
    public async Task CancelReceived_Returns409()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 10m);

        var created = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 1 });
        var id = created.GetProperty("id").GetInt32();

        (await client.PostAsync($"/api/purchasing/orders/{id}/order", null)).EnsureSuccessStatusCode();
        (await client.PostAsync($"/api/purchasing/orders/{id}/receive", null)).EnsureSuccessStatusCode();

        var cancel = await client.PostAsync($"/api/purchasing/orders/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, cancel.StatusCode);
    }

    [Fact]
    public async Task CancelDraft_Succeeds()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 10m);

        var created = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 1 });
        var id = created.GetProperty("id").GetInt32();

        var cancel = await client.PostAsync($"/api/purchasing/orders/{id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var body = await cancel.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)PurchaseOrderStatus.Cancelled, body.GetProperty("status").GetInt32());
        Assert.NotEqual(JsonValueKind.Null, body.GetProperty("cancelledAt").ValueKind);
    }

    [Fact]
    public async Task CreateDraft_UnknownWarehouseOrItem_Returns404()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");

        var unknownWarehouse = await client.PostAsJsonAsync(
            "/api/purchasing/orders",
            OrderPayload(supplierId, 999_999, new { itemId, quantity = 1, unitCost = 5m }));
        Assert.Equal(HttpStatusCode.NotFound, unknownWarehouse.StatusCode);

        var unknownItem = await client.PostAsJsonAsync(
            "/api/purchasing/orders",
            OrderPayload(supplierId, warehouseId, new { itemId = 999_999, quantity = 1, unitCost = 5m }));
        Assert.Equal(HttpStatusCode.NotFound, unknownItem.StatusCode);
    }

    [Fact]
    public async Task CreateDraft_InactiveSupplier_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");

        var delete = await client.DeleteAsync($"/api/purchasing/suppliers/{supplierId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var response = await client.PostAsJsonAsync(
            "/api/purchasing/orders",
            OrderPayload(supplierId, warehouseId, new { itemId, quantity = 1, unitCost = 5m }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateDraft_InvalidPayload_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");

        var emptyItems = await client.PostAsJsonAsync(
            "/api/purchasing/orders", new { supplierId, warehouseId, items = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.BadRequest, emptyItems.StatusCode);

        var zeroQuantity = await client.PostAsJsonAsync(
            "/api/purchasing/orders",
            OrderPayload(supplierId, warehouseId, new { itemId, quantity = 0, unitCost = 5m }));
        Assert.Equal(HttpStatusCode.BadRequest, zeroQuantity.StatusCode);

        var noWarehouse = await client.PostAsJsonAsync(
            "/api/purchasing/orders",
            new { supplierId, items = new[] { new { itemId, quantity = 1, unitCost = 5m } } });
        Assert.Equal(HttpStatusCode.BadRequest, noWarehouse.StatusCode);
    }

    [Fact]
    public async Task GetOrders_FiltersByStatusAndSupplier()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH PO {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-PO-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-PO-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 10m);

        var draft = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 1 });
        var ordered = await CreateOrderAsync(client, supplierId, warehouseId,
            new { itemId, quantity = 2 });
        var orderedId = ordered.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{orderedId}/order", null)).EnsureSuccessStatusCode();

        var list = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/orders?supplierId={supplierId}&status=Ordered");

        Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
        var row = list.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(orderedId, row.GetProperty("id").GetInt32());
        Assert.Equal(1, row.GetProperty("itemCount").GetInt32());
        Assert.Equal((int)PurchaseOrderStatus.Ordered, row.GetProperty("status").GetInt32());
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(),
            r => r.GetProperty("id").GetInt32() == draft.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task WarehouseWorker_Returns403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var list = await client.GetAsync("/api/purchasing/orders");
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);

        var create = await client.PostAsJsonAsync(
            "/api/purchasing/orders", new { supplierId = 1, warehouseId = 1, items = Array.Empty<object>() });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);
    }

    [Fact]
    public async Task Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var list = await client.GetAsync("/api/purchasing/orders");
        Assert.Equal(HttpStatusCode.Unauthorized, list.StatusCode);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];

    private static object OrderPayload(int supplierId, int warehouseId, params object[] items) => new
    {
        supplierId,
        warehouseId,
        expectedDeliveryDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
        notes = "Тестове замовлення",
        items,
    };

    private static async Task<JsonElement> CreateOrderAsync(
        HttpClient client, int supplierId, int warehouseId, params object[] items)
    {
        var response = await client.PostAsJsonAsync(
            "/api/purchasing/orders", OrderPayload(supplierId, warehouseId, items));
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
            address = "Київ, вул. Тестова 1",
            paymentTermsDays = 14,
            deliveryTerms = "Нова Пошта",
            minOrderAmount = 1000m,
            currency,
            leadTimeDays = 5,
            notes = "Тестовий постачальник",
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
