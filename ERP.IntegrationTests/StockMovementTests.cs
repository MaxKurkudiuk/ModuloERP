using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 15.2: manual receive/write-off via POST /api/stocks/adjust must leave
// Inbound/Outbound rows in the movements journal, attributed to the caller.
[Collection("integration")]
public class StockMovementTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task AdjustStock_Receive_LogsInboundMovement()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync(client);
        var warehouseId = await CreateWarehouseAsync(client);

        var adjust = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 5 });
        adjust.EnsureSuccessStatusCode();

        var logged = await SingleMovementAsync(warehouseId, itemId);
        Assert.Equal(StockMovementType.Inbound, logged.Type);
        Assert.Equal(warehouseId, logged.SourceWarehouseId);
        Assert.Null(logged.TargetWarehouseId);
        Assert.Equal(5, logged.Quantity);
        Assert.Equal("Тест Менеджер", logged.CreatedBy);
    }

    [Fact]
    public async Task AdjustStock_WriteOff_LogsOutboundMovement()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync(client);
        var warehouseId = await CreateWarehouseAsync(client);

        var receive = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });
        receive.EnsureSuccessStatusCode();
        var writeOff = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = -4 });
        writeOff.EnsureSuccessStatusCode();

        var logged = await SingleMovementAsync(
            warehouseId, itemId, StockMovementType.Outbound);
        Assert.Equal(warehouseId, logged.SourceWarehouseId);
        Assert.Null(logged.TargetWarehouseId);
        Assert.Equal(4, logged.Quantity);
        Assert.Equal("Тест Менеджер", logged.CreatedBy);
    }

    [Fact]
    public async Task GetMovements_ReturnsNewestFirstWithJoinedNames()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync(client);
        var warehouseId = await CreateWarehouseAsync(client);

        var receive = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });
        receive.EnsureSuccessStatusCode();
        var writeOff = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = -4 });
        writeOff.EnsureSuccessStatusCode();

        var response = await client.GetAsync(
            $"/api/stocks/movements?warehouseId={warehouseId}");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(2, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, body.GetProperty("page").GetInt32());
        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);

        // Newest first: the write-off lands on top.
        Assert.Equal(1, items[0].GetProperty("type").GetInt32()); // Outbound
        Assert.Equal(4, items[0].GetProperty("quantity").GetInt32());
        Assert.Equal(0, items[1].GetProperty("type").GetInt32()); // Inbound
        Assert.Equal(10, items[1].GetProperty("quantity").GetInt32());

        foreach (var row in items)
        {
            Assert.True(row.GetProperty("itemCode").GetString()!.StartsWith("SKU-MV-"));
            Assert.Equal("Movement test item", row.GetProperty("itemName").GetString());
            Assert.Equal(warehouseId, row.GetProperty("sourceWarehouseId").GetInt32());
            Assert.True(row.GetProperty("sourceWarehouseName").GetString()!.StartsWith("WH mv "));
            Assert.Equal(JsonValueKind.Null, row.GetProperty("targetWarehouseId").ValueKind);
            Assert.Equal("Тест Менеджер", row.GetProperty("createdBy").GetString());
        }
    }

    [Fact]
    public async Task GetMovements_FiltersByWarehouseTypeAndDate()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync(client);
        var fromId = await CreateWarehouseAsync(client);
        var toId = await CreateWarehouseAsync(client);

        var receive = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId = fromId, itemId, quantity = 10 });
        receive.EnsureSuccessStatusCode();
        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = fromId,
            toWarehouseId = toId,
            itemId,
            quantity = 3,
        });
        transfer.EnsureSuccessStatusCode();

        // Warehouse filter matches either leg of the transfer.
        var byTarget = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={toId}");
        Assert.Equal(1, byTarget.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, byTarget.GetProperty("items").EnumerateArray().First()
            .GetProperty("type").GetInt32()); // Transfer

        var bySource = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={fromId}");
        Assert.Equal(2, bySource.GetProperty("totalCount").GetInt32());

        // Type filter: only the transfer row.
        var byType = await client.GetFromJsonAsync<JsonElement>(
            "/api/stocks/movements?type=2");
        Assert.True(byType.GetProperty("totalCount").GetInt32() >= 1);
        Assert.All(byType.GetProperty("items").EnumerateArray(),
            row => Assert.Equal(2, row.GetProperty("type").GetInt32()));

        // Date filter: nothing happened in year 2999.
        var byDate = await client.GetFromJsonAsync<JsonElement>(
            "/api/stocks/movements?fromDate=2999-01-01T00:00:00Z");
        Assert.Equal(0, byDate.GetProperty("totalCount").GetInt32());
        Assert.Empty(byDate.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task GetMovements_Paginates()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync(client);
        var warehouseId = await CreateWarehouseAsync(client);

        foreach (var qty in new[] { 5, 6 })
        {
            var adjust = await client.PostAsJsonAsync(
                "/api/stocks/adjust", new { warehouseId, itemId, quantity = qty });
            adjust.EnsureSuccessStatusCode();
        }

        var page = await client.GetFromJsonAsync<JsonElement>(
            $"/api/stocks/movements?warehouseId={warehouseId}&page=2&pageSize=1");

        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page.GetProperty("page").GetInt32());
        Assert.Equal(1, page.GetProperty("pageSize").GetInt32());
        Assert.Single(page.GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task GetMovements_DateWithoutTimeZone_DoesNotFail()
    {
        // The frontend date picker sends bare local bounds ("2026-10-16T00:00:00",
        // no offset), which Npgsql rejects against timestamptz — must be 200, not 500.
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync(
            "/api/stocks/movements?fromDate=2020-01-01T00:00:00&toDate=2999-12-31T23:59:59");

        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetMovements_Anonymous_Returns401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var response = await client.GetAsync("/api/stocks/movements");

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<int> CreateItemAsync(HttpClient client)
    {
        var code = $"SKU-MV-{Guid.NewGuid():N}";
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code, name = "Movement test item", basePrice = 10m });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task<int> CreateWarehouseAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"WH mv {Guid.NewGuid():N}", location = "Test" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task<StockMovement> SingleMovementAsync(
        int warehouseId, int itemId, StockMovementType? type = null)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var query = scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements
            .Where(m => m.SourceWarehouseId == warehouseId && m.ItemId == itemId);
        if (type.HasValue)
        {
            query = query.Where(m => m.Type == type.Value);
        }
        return await query.SingleAsync();
    }
}
