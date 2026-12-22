using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Inventory.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 22, Step 5: /api/analytics/* and the stock GET endpoints now answer
// from the analytics read models instead of source-schema joins. TestFixture
// runs Analytics:ProjectionMode=Inline, so every POST is projected before the
// (sequential) GET. Shared container: each test owns uniquely tagged rows and
// asserts on deltas, never on absolute counts.
[Collection("integration")]
public class ReadModelQueryTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetStocks_ReturnsProjectedRowsWithNames()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var warehouseId = await CreateWarehouseAsync(client);
        var itemId = await CreateItemAsync(client, "Read model row");

        await AdjustAsync(client, warehouseId, itemId, 4);

        var stocks = await client.GetFromJsonAsync<JsonElement>($"/api/stocks/{warehouseId}");
        var row = stocks.EnumerateArray()
            .Single(s => s.GetProperty("itemId").GetInt32() == itemId);

        Assert.Equal(4, row.GetProperty("quantity").GetInt32());
        Assert.Equal("Read model row", row.GetProperty("itemName").GetString());
        Assert.StartsWith("SKU-RM-", row.GetProperty("itemCode").GetString()!);
        Assert.StartsWith("WH rm ", row.GetProperty("warehouseName").GetString()!);
        Assert.True(row.GetProperty("id").GetInt32() > 0);
    }

    [Fact]
    public async Task GetStocks_UnknownWarehouse_Returns404()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var response = await client.GetAsync("/api/stocks/999999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetMovements_MapsSourceIdAndFiltersByType()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var warehouseId = await CreateWarehouseAsync(client);
        var itemId = await CreateItemAsync(client, "Movement query item");

        await AdjustAsync(client, warehouseId, itemId, 5);
        await AdjustAsync(client, warehouseId, itemId, -2);

        using var scope = _fixture.Factory.Services.CreateScope();
        var outboundSourceId = await scope.ServiceProvider
            .GetRequiredService<InventoryDbContext>()
            .StockMovements
            .Where(m => m.SourceWarehouseId == warehouseId && m.ItemId == itemId && m.Quantity == 2)
            .Select(m => m.Id)
            .SingleAsync();

        var outbound = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&type=Outbound");
        Assert.Equal(1, outbound.GetProperty("totalCount").GetInt32());

        var movement = outbound.GetProperty("items").EnumerateArray().Single();
        Assert.Equal("Movement query item", movement.GetProperty("itemName").GetString());
        // The read model reuses the source journal id, so the contract is stable.
        Assert.Equal(outboundSourceId, movement.GetProperty("id").GetInt32());

        var inbound = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&type=Inbound");
        Assert.Equal(1, inbound.GetProperty("totalCount").GetInt32());
        Assert.Equal(5, inbound.GetProperty("items").EnumerateArray().Single()
            .GetProperty("quantity").GetInt32());
    }

    [Fact]
    public async Task GetMovements_PagesNewestFirstAndFiltersByDate()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var warehouseId = await CreateWarehouseAsync(client);
        var itemId = await CreateItemAsync(client, "Movement paging item");

        await AdjustAsync(client, warehouseId, itemId, 5);
        await AdjustAsync(client, warehouseId, itemId, -2);

        var page = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&page=1&pageSize=1");
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());
        Assert.Equal(1, page.GetProperty("pageSize").GetInt32());
        var first = page.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(1, first.GetProperty("type").GetInt32()); // Outbound, newest first

        // A bare local bound (no offset) must not blow up Npgsql (no HTTP 500).
        var future = Uri.EscapeDataString(DateTime.UtcNow.AddDays(1).ToString("O"));
        var empty = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&fromDate={future}");
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());

        var past = Uri.EscapeDataString(DateTime.UtcNow.AddDays(-1).ToString("O"));
        var none = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&toDate={past}");
        Assert.Equal(0, none.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task GetStatus_ReturnsEveryProjection_ForAdminOnly()
    {
        var client = _fixture.Client;

        // Anonymous: 401.
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/analytics/read-models/status")).StatusCode);

        // Manager: authenticated but not Admin.
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await _fixture.LoginAsManagerAsync());
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/analytics/read-models/status")).StatusCode);

        // Admin: the five projections with their checkpoint state.
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", await _fixture.LoginAsAdminAsync());
        var status = await client.GetFromJsonAsync<JsonElement>("/api/analytics/read-models/status");

        Assert.NotEqual(JsonValueKind.Null, status.GetProperty("checkedAt").ValueKind);
        var projections = status.GetProperty("projections").EnumerateArray().ToList();
        Assert.Equal(
            new[] { "Items", "Warehouses", "StockLevels", "StockMovements", "Orders" },
            projections.Select(p => p.GetProperty("name").GetString()).ToArray());

        // Stage 31 Крок 3: the per-projection lag counter is gone - the read
        // models are fed exclusively by journal facts, so the status payload
        // carries the journal delivery backlog instead.
        var outbox = status.GetProperty("outbox");
        Assert.True(outbox.GetProperty("pending").GetInt32() >= 0);
        Assert.True(outbox.GetProperty("failed").GetInt32() >= 0);
        Assert.All(projections, p => Assert.True(p.GetProperty("count").GetInt32() >= 0));

        // Leave the shared client unauthenticated for the next test class.
        client.DefaultRequestHeaders.Authorization = null;
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private static async Task<int> CreateWarehouseAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"WH rm {Guid.NewGuid():N}", location = "Test" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateItemAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code = $"SKU-RM-{Guid.NewGuid():N}", name, basePrice = 10m });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task AdjustAsync(HttpClient client, int warehouseId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        response.EnsureSuccessStatusCode();
    }
}
