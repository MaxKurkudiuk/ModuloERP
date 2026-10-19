using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

[Collection("integration")]
public class StockTransferTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task TransferStock_MovesUnitsBetweenWarehouses()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync($"STOCK-TR-{Guid.NewGuid():N}");
        var fromId = await CreateWarehouseAsync(client, $"WH tr-from {Guid.NewGuid():N}");
        var toId = await CreateWarehouseAsync(client, $"WH tr-to {Guid.NewGuid():N}");
        await AdjustAsync(client, fromId, itemId, 10);

        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = fromId,
            toWarehouseId = toId,
            itemId,
            quantity = 4,
        });

        Assert.Equal(HttpStatusCode.OK, transfer.StatusCode);
        Assert.Equal(6, await StockOfAsync(fromId, itemId));
        Assert.Equal(4, await StockOfAsync(toId, itemId));
    }

    [Fact]
    public async Task TransferStock_WithoutEnoughStock_Returns400AndChangesNothing()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync($"STOCK-TR-{Guid.NewGuid():N}");
        var fromId = await CreateWarehouseAsync(client, $"WH tr-from {Guid.NewGuid():N}");
        var toId = await CreateWarehouseAsync(client, $"WH tr-to {Guid.NewGuid():N}");
        await AdjustAsync(client, fromId, itemId, 3);

        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = fromId,
            toWarehouseId = toId,
            itemId,
            quantity = 5,
        });

        // Atomic: 400 and both sides untouched (no target row created).
        Assert.Equal(HttpStatusCode.BadRequest, transfer.StatusCode);
        Assert.Equal(3, await StockOfAsync(fromId, itemId));
        Assert.Null(await StockOrNullAsync(toId, itemId));
    }

    [Fact]
    public async Task TransferStock_SameWarehouse_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync($"STOCK-TR-{Guid.NewGuid():N}");
        var warehouseId = await CreateWarehouseAsync(client, $"WH tr-same {Guid.NewGuid():N}");

        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = warehouseId,
            toWarehouseId = warehouseId,
            itemId,
            quantity = 1,
        });

        Assert.Equal(HttpStatusCode.BadRequest, transfer.StatusCode);
    }

    [Fact]
    public async Task TransferStock_UnknownWarehouse_Returns404()
    {        
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync($"STOCK-TR-{Guid.NewGuid():N}");

        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = 999999,
            toWarehouseId = 999998,
            itemId,
            quantity = 1,
        });

        Assert.Equal(HttpStatusCode.NotFound, transfer.StatusCode);
    }

    [Fact]
    public async Task TransferStock_CreatesSingleTransferMovementLog()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var itemId = await CreateItemAsync($"STOCK-TR-{Guid.NewGuid():N}");
        var fromId = await CreateWarehouseAsync(client, $"WH tr-from {Guid.NewGuid():N}");
        var toId = await CreateWarehouseAsync(client, $"WH tr-to {Guid.NewGuid():N}");
        await AdjustAsync(client, fromId, itemId, 10);

        // The receive above logs its own Inbound row; the transfer must add
        // exactly one Transfer row attributed to the manager.
        var transfer = await client.PostAsJsonAsync("/api/stocks/transfer", new
        {
            fromWarehouseId = fromId,
            toWarehouseId = toId,
            itemId,
            quantity = 4,
        });
        transfer.EnsureSuccessStatusCode();

        using var scope = _fixture.Factory.Services.CreateScope();
        var movements = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements
            .Where(m => m.ItemId == itemId && (m.SourceWarehouseId == fromId || m.TargetWarehouseId == toId))
            .ToListAsync();

        var logged = Assert.Single(movements, m => m.Type == StockMovementType.Transfer);
        Assert.Equal(fromId, logged.SourceWarehouseId);
        Assert.Equal(toId, logged.TargetWarehouseId);
        Assert.Equal(4, logged.Quantity);
        Assert.Equal("Тест Менеджер", logged.CreatedBy);
    }

    private async Task<int> CreateWarehouseAsync(HttpClient client, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name, location = "Test" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task<int> CreateItemAsync(string code)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var item = new CoreItem
        {
            Code = code,
            Name = "Transfer test item",
            Type = "Product",
            BasePrice = 10m,
        };
        core.Items.Add(item);
        await core.SaveChangesAsync();
        return item.Id;
    }

    private async Task AdjustAsync(HttpClient client, int warehouseId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        response.EnsureSuccessStatusCode();
    }

    private async Task<int> StockOfAsync(int warehouseId, int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var stock = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Stocks
            .SingleAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        return stock.Quantity;
    }

    private async Task<int?> StockOrNullAsync(int warehouseId, int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var stock = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Stocks
            .SingleOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        return stock?.Quantity;
    }
}
