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
        Assert.Equal("test-manager", logged.CreatedBy);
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
        Assert.Equal("test-manager", logged.CreatedBy);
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
