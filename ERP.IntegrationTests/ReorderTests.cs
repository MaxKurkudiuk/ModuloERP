using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 20.5: reorder rules, stock-based suggestions and automatic Draft
// generation. The shared container keeps rules and drafts across tests, and
// /reorder/generate is global by design, so every test owns a unique
// (warehouse, item, supplier) triple and asserts only on its own rows.
[Collection("integration")]
public class ReorderTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateRule_ReturnsNamesAndAppearsInList()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", $"Товар {tag}");

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 20);

        Assert.Equal(warehouseId, rule.GetProperty("warehouseId").GetInt32());
        Assert.Equal($"WH ROR {tag}", rule.GetProperty("warehouseName").GetString());
        Assert.Equal($"SKU-ROR-{tag}", rule.GetProperty("itemCode").GetString());
        Assert.Equal($"Постачальник {tag}", rule.GetProperty("supplierName").GetString());
        Assert.Equal(5, rule.GetProperty("minQuantity").GetInt32());
        Assert.Equal(20, rule.GetProperty("targetQuantity").GetInt32());
        Assert.True(rule.GetProperty("isActive").GetBoolean());

        var list = await GetRulesAsync(client);
        Assert.Contains(list.EnumerateArray(), r => r.GetProperty("id").GetInt32() == rule.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task CreateRule_TargetNotGreaterThanMin_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");

        var response = await client.PostAsJsonAsync("/api/purchasing/reorder-rules", new
        {
            warehouseId,
            itemId,
            supplierId,
            minQuantity = 10,
            targetQuantity = 10,
            isActive = true,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CreateRule_DuplicatePair_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");

        await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 20);

        var duplicate = await client.PostAsJsonAsync("/api/purchasing/reorder-rules", new
        {
            warehouseId,
            itemId,
            supplierId,
            minQuantity = 1,
            targetQuantity = 2,
            isActive = true,
        });

        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    [Fact]
    public async Task UpdateRule_ReactivatesDeactivatedRule()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 20);
        var ruleId = rule.GetProperty("id").GetInt32();

        var deleted = await client.DeleteAsync($"/api/purchasing/reorder-rules/{ruleId}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var inactive = await GetRulesAsync(client, active: false);
        var row = inactive.EnumerateArray().Single(r => r.GetProperty("id").GetInt32() == ruleId);
        Assert.False(row.GetProperty("isActive").GetBoolean());

        // The unique (warehouse, item) index keeps the row, so reactivation is
        // an update rather than a second insert.
        var updated = await client.PutAsJsonAsync($"/api/purchasing/reorder-rules/{ruleId}", new
        {
            warehouseId,
            itemId,
            supplierId,
            minQuantity = 3,
            targetQuantity = 30,
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);

        var body = await updated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("isActive").GetBoolean());
        Assert.Equal(3, body.GetProperty("minQuantity").GetInt32());
        Assert.Equal(30, body.GetProperty("targetQuantity").GetInt32());
    }

    [Fact]
    public async Task CreateRule_UnknownWarehouse_Returns404()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");

        var response = await client.PostAsJsonAsync("/api/purchasing/reorder-rules", new
        {
            warehouseId = 999999,
            itemId,
            supplierId,
            minQuantity = 1,
            targetQuantity = 2,
            isActive = true,
        });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CreateRule_InactiveSupplier_Returns400()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");

        (await client.DeleteAsync($"/api/purchasing/suppliers/{supplierId}")).EnsureSuccessStatusCode();

        var response = await client.PostAsJsonAsync("/api/purchasing/reorder-rules", new
        {
            warehouseId,
            itemId,
            supplierId,
            minQuantity = 1,
            targetQuantity = 2,
            isActive = true,
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Suggestion_StockAtMin_CanGenerate()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 7.5m);
        await AdjustStockAsync(client, warehouseId, itemId, 5);

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 20);
        var ruleId = rule.GetProperty("id").GetInt32();

        var suggestion = await GetSuggestionAsync(client, ruleId);
        Assert.Equal(5, suggestion.GetProperty("currentQuantity").GetInt32());
        Assert.True(suggestion.GetProperty("canGenerate").GetBoolean());
        Assert.Equal(JsonValueKind.Null, suggestion.GetProperty("skipReason").ValueKind);
        Assert.Equal(15, suggestion.GetProperty("suggestedQuantity").GetInt32());
        Assert.Equal(7.5m, suggestion.GetProperty("unitCost").GetDecimal());
        Assert.Equal("UAH", suggestion.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task Suggestion_UsesSupplierMinOrderQuantity()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");
        // Target - current = 10, but the supplier only sells in packs of 12.
        await SetPriceAsync(client, supplierId, itemId, 4m, minOrderQuantity: 12);

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 2, 10);
        var ruleId = rule.GetProperty("id").GetInt32();

        var suggestion = await GetSuggestionAsync(client, ruleId);
        Assert.True(suggestion.GetProperty("canGenerate").GetBoolean());
        Assert.Equal(12, suggestion.GetProperty("suggestedQuantity").GetInt32());
    }

    [Fact]
    public async Task Suggestion_SufficientStock_CannotGenerate()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);
        await AdjustStockAsync(client, warehouseId, itemId, 10);

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 20);
        var ruleId = rule.GetProperty("id").GetInt32();

        var suggestion = await GetSuggestionAsync(client, ruleId);
        Assert.False(suggestion.GetProperty("canGenerate").GetBoolean());
        Assert.Equal("Достатньо на складі", suggestion.GetProperty("skipReason").GetString());
        Assert.Equal(0, suggestion.GetProperty("suggestedQuantity").GetInt32());
    }

    [Fact]
    public async Task Suggestion_WithoutPrice_CannotGenerate()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 20);
        var ruleId = rule.GetProperty("id").GetInt32();

        var suggestion = await GetSuggestionAsync(client, ruleId);
        Assert.False(suggestion.GetProperty("canGenerate").GetBoolean());
        Assert.Equal("Немає прайсу", suggestion.GetProperty("skipReason").GetString());
    }

    [Fact]
    public async Task Generate_GroupsBySupplierAndWarehouse()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierA = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник A {tag}");
        var supplierB = await CreateSupplierAsync(client, $"SUP-RB-{tag}", $"Постачальник B {tag}");
        var itemA1 = await CreateItemAsync(client, $"SKU-RA1-{tag}", "Товар A1");
        var itemA2 = await CreateItemAsync(client, $"SKU-RA2-{tag}", "Товар A2");
        var itemB1 = await CreateItemAsync(client, $"SKU-RB1-{tag}", "Товар B1");

        await SetPriceAsync(client, supplierA, itemA1, 2m);
        await SetPriceAsync(client, supplierA, itemA2, 3m);
        await SetPriceAsync(client, supplierB, itemB1, 4m);

        await CreateRuleAsync(client, warehouseId, itemA1, supplierA, 5, 10);
        await CreateRuleAsync(client, warehouseId, itemA2, supplierA, 5, 10);
        await CreateRuleAsync(client, warehouseId, itemB1, supplierB, 5, 10);

        var result = await GenerateAsync(client);

        var created = result.GetProperty("createdOrders").EnumerateArray()
            .Where(o => o.GetProperty("warehouseId").GetInt32() == warehouseId
                && (o.GetProperty("supplierId").GetInt32() == supplierA
                    || o.GetProperty("supplierId").GetInt32() == supplierB))
            .ToList();

        Assert.Equal(2, created.Count);

        var orderA = created.Single(o => o.GetProperty("supplierId").GetInt32() == supplierA);
        Assert.Equal(2, orderA.GetProperty("itemCount").GetInt32());
        Assert.Equal(50m, orderA.GetProperty("totalAmount").GetDecimal()); // 10*2 + 10*3

        var orderB = created.Single(o => o.GetProperty("supplierId").GetInt32() == supplierB);
        Assert.Equal(1, orderB.GetProperty("itemCount").GetInt32());
        Assert.Equal(40m, orderB.GetProperty("totalAmount").GetDecimal()); // 10*4

        // Auto drafts are ordinary Draft orders with Source = AutoReorder (1).
        var details = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/orders/{orderA.GetProperty("id").GetInt32()}");
        Assert.Equal(0, details.GetProperty("status").GetInt32());
        Assert.Equal(1, details.GetProperty("source").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(details.GetProperty("notes").GetString()));
        Assert.Equal("Тест Менеджер", details.GetProperty("createdBy").GetString());
    }

    [Fact]
    public async Task Generate_Twice_DoesNotDuplicateDrafts()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 10);
        var ruleId = rule.GetProperty("id").GetInt32();

        var first = await GenerateAsync(client);
        Assert.Contains(first.GetProperty("createdOrders").EnumerateArray(),
            o => o.GetProperty("supplierId").GetInt32() == supplierId);

        var second = await GenerateAsync(client);
        Assert.DoesNotContain(second.GetProperty("createdOrders").EnumerateArray(),
            o => o.GetProperty("supplierId").GetInt32() == supplierId);

        var skipped = second.GetProperty("skippedItems").EnumerateArray()
            .Single(s => s.GetProperty("ruleId").GetInt32() == ruleId);
        Assert.Equal("Вже є відкрите замовлення", skipped.GetProperty("reason").GetString());

        // Exactly one open draft for this supplier/warehouse pair.
        var orders = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/orders?supplierId={supplierId}&warehouseId={warehouseId}");
        Assert.Equal(1, orders.GetProperty("totalCount").GetInt32());

        var suggestion = await GetSuggestionAsync(client, ruleId);
        Assert.False(suggestion.GetProperty("canGenerate").GetBoolean());
        Assert.Equal("Вже є відкрите замовлення", suggestion.GetProperty("skipReason").GetString());
    }

    [Fact]
    public async Task Generate_SkipsRuleWithoutPrice()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 10);
        var ruleId = rule.GetProperty("id").GetInt32();

        var result = await GenerateAsync(client);

        var skipped = result.GetProperty("skippedItems").EnumerateArray()
            .Single(s => s.GetProperty("ruleId").GetInt32() == ruleId);
        Assert.Equal("Немає прайсу", skipped.GetProperty("reason").GetString());

        var orders = await client.GetFromJsonAsync<JsonElement>(
            $"/api/purchasing/orders?supplierId={supplierId}&warehouseId={warehouseId}");
        Assert.Equal(0, orders.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task InactiveRule_IsIgnoredBySuggestionsAndGeneration()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var tag = NewTag();
        var warehouseId = await CreateWarehouseAsync(client, $"WH ROR {tag}");
        var supplierId = await CreateSupplierAsync(client, $"SUP-ROR-{tag}", $"Постачальник {tag}");
        var itemId = await CreateItemAsync(client, $"SKU-ROR-{tag}", "Товар");
        await SetPriceAsync(client, supplierId, itemId, 5m);

        var rule = await CreateRuleAsync(client, warehouseId, itemId, supplierId, 5, 10);
        var ruleId = rule.GetProperty("id").GetInt32();

        (await client.DeleteAsync($"/api/purchasing/reorder-rules/{ruleId}")).EnsureSuccessStatusCode();

        var suggestions = await GetSuggestionsAsync(client);
        Assert.DoesNotContain(suggestions.EnumerateArray(),
            s => s.GetProperty("ruleId").GetInt32() == ruleId);

        var result = await GenerateAsync(client);
        Assert.DoesNotContain(result.GetProperty("createdOrders").EnumerateArray(),
            o => o.GetProperty("supplierId").GetInt32() == supplierId);
        Assert.DoesNotContain(result.GetProperty("skippedItems").EnumerateArray(),
            s => s.GetProperty("ruleId").GetInt32() == ruleId);
    }

    [Fact]
    public async Task WarehouseWorker_Reorder_Returns403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/purchasing/reorder-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/purchasing/reorder/suggestions")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/purchasing/reorder/generate", null)).StatusCode);
    }

    [Fact]
    public async Task Anonymous_Reorder_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/purchasing/reorder-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/purchasing/reorder/generate", null)).StatusCode);
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..12];

    private static async Task<JsonElement> CreateRuleAsync(
        HttpClient client, int warehouseId, int itemId, int supplierId,
        int minQuantity, int targetQuantity, bool isActive = true)
    {
        var response = await client.PostAsJsonAsync("/api/purchasing/reorder-rules", new
        {
            warehouseId,
            itemId,
            supplierId,
            minQuantity,
            targetQuantity,
            isActive,
        });
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetRulesAsync(HttpClient client, bool? active = null)
    {
        var url = active.HasValue
            ? $"/api/purchasing/reorder-rules?active={active.Value.ToString().ToLowerInvariant()}"
            : "/api/purchasing/reorder-rules";
        return await client.GetFromJsonAsync<JsonElement>(url);
    }

    private static async Task<JsonElement> GetSuggestionsAsync(HttpClient client)
        => await client.GetFromJsonAsync<JsonElement>("/api/purchasing/reorder/suggestions");

    private static async Task<JsonElement> GetSuggestionAsync(HttpClient client, int ruleId)
    {
        var suggestions = await GetSuggestionsAsync(client);
        return suggestions.EnumerateArray()
            .Single(s => s.GetProperty("ruleId").GetInt32() == ruleId);
    }

    private static async Task<JsonElement> GenerateAsync(HttpClient client)
    {
        var response = await client.PostAsync("/api/purchasing/reorder/generate", null);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task AdjustStockAsync(
        HttpClient client, int warehouseId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        response.EnsureSuccessStatusCode();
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
