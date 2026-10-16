using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Inventory.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 14.4: the frontend quick-create flow is POST /api/items followed by
// POST /api/stocks/adjust (receive). These tests lock both edge cases:
// case-insensitive duplicate SKU and stock-row creation after quick-create.
[Collection("integration")]
public class QuickItemReceiveTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task QuickCreate_ThenReceive_CreatesStockRowWithPositiveQuantity()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // 1. Quick-create the item card (exactly what the stock modal mini-form sends).
        var code = $"SKU-QUICK-{Guid.NewGuid():N}";
        var created = await client.PostAsJsonAsync("/api/items", new
        {
            code,
            name = "Quick-created item",
            basePrice = 99.99m,
        });
        created.EnsureSuccessStatusCode();
        var itemId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        // 2. Receive units onto a fresh warehouse (the "Провести" step).
        var warehouse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"WH quick {Guid.NewGuid():N}", location = "Test" });
        warehouse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var adjust = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 7 });
        adjust.EnsureSuccessStatusCode();

        // 3. A new stock row must exist with Quantity > 0.
        using var scope = _fixture.Factory.Services.CreateScope();
        var stock = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Stocks
            .SingleOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        Assert.NotNull(stock);
        Assert.True(stock.Quantity > 0, $"Expected Quantity > 0, got {stock?.Quantity}");
        Assert.Equal(7, stock.Quantity);
    }

    [Fact]
    public async Task QuickCreate_DuplicateCodeDifferentCase_Returns400WithMessage()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var code = $"SKU-CASE-{Guid.NewGuid():N}";
        var first = await client.PostAsJsonAsync("/api/items", new
        {
            code,
            name = "First item",
            basePrice = 10m,
        });
        first.EnsureSuccessStatusCode();

        // Same code in different case — service compares case-insensitively.
        var second = await client.PostAsJsonAsync("/api/items", new
        {
            code = code.ToLowerInvariant(),
            name = "Second item",
            basePrice = 20m,
        });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        var body = await second.Content.ReadAsStringAsync();
        Assert.Contains("Товар з таким артикулом уже існує", body);
    }
}
