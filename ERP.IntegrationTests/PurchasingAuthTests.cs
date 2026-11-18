using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 20.10: purchasing auth matrix — anonymous 401, WarehouseWorker 403 on
// read and write, Manager read+write. /repost is the one Admin-only route, so
// the Manager test also pins the 403 it gets there. The shared container means
// every created row is isolated by a unique SUP-/SKU-AUTH- tag.
[Collection("integration")]
public class PurchasingAuthTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Anonymous_PurchasingEndpoints_Return401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/purchasing/suppliers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/purchasing/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/purchasing/reorder-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/purchasing/reorder/suggestions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/purchasing/reorder/generate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/purchasing/orders/1/receive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/purchasing/orders/1/repost", null)).StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_PurchasingEndpoints_Return403()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        // A legitimately orderable/receivable order proves the 403 is the role
        // gate and not a missing/closed record.
        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH AUTH {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-AUTH-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-AUTH-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);
        var order = await CreateOrderAsync(client, supplierId, warehouseId, itemId, 1);
        var orderId = order.GetProperty("id").GetInt32();
        (await client.PostAsync($"/api/purchasing/orders/{orderId}/order", null))
            .EnsureSuccessStatusCode();

        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/purchasing/suppliers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/purchasing/suppliers", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/purchasing/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/purchasing/orders", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/purchasing/reorder-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/purchasing/reorder/suggestions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/purchasing/reorder/generate", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync($"/api/purchasing/orders/{orderId}/receive", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync($"/api/purchasing/orders/{orderId}/repost", null)).StatusCode);
    }

    [Fact]
    public async Task Manager_CanReadAndWritePurchasingEndpoints()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();

        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/purchasing/suppliers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/purchasing/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/purchasing/reorder-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/purchasing/reorder/suggestions")).StatusCode);

        var supplier = await client.PostAsJsonAsync("/api/purchasing/suppliers", new
        {
            code = $"SUP-AUTH-{tag}",
            name = $"Постачальник {tag}",
            contactPerson = "Іван Петренко",
            email = "buyer@example.com",
            phone = "+380441234567",
            address = "Київ",
            paymentTermsDays = 14,
            deliveryTerms = "Нова Пошта",
            minOrderAmount = 1000m,
            currency = "UAH",
            leadTimeDays = 5,
            notes = "Тест доступу",
        });
        Assert.Equal(HttpStatusCode.Created, supplier.StatusCode);

        var warehouseId = await CreateWarehouseAsync(client, $"WH AUTH {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-AUTH-{tag}", "Товар");
        var supplierId = (await supplier.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var rule = await client.PostAsJsonAsync("/api/purchasing/reorder-rules", new
        {
            warehouseId,
            itemId,
            supplierId,
            minQuantity = 2,
            targetQuantity = 10,
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.Created, rule.StatusCode);

        // Manager may not use the Admin-only repair path.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/purchasing/orders/1/repost", null)).StatusCode);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];

    private static async Task<JsonElement> CreateOrderAsync(
        HttpClient client, int supplierId, int warehouseId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync("/api/purchasing/orders", new
        {
            supplierId,
            warehouseId,
            notes = "Тест доступу",
            items = new[] { new { itemId, quantity } },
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
