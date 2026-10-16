using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 16.2: own rows are isolated by unique SKU prefix (shared container).
[Collection("integration")]
public class AnalyticsLowStockTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetLowStock_ReturnsThinnestFirstWithJoinedNames()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N");
        var warehouseId = await CreateWarehouseAsync(client, tag);
        var lowId = await CreateItemAsync(client, $"SKU-LOW-{tag}", "Low item");
        var zeroId = await CreateItemAsync(client, $"SKU-ZERO-{tag}", "Zero item");
        var okId = await CreateItemAsync(client, $"SKU-OK-{tag}", "Healthy item");

        await AdjustAsync(client, warehouseId, lowId, 3);
        await AdjustAsync(client, warehouseId, zeroId, 5);
        await AdjustAsync(client, warehouseId, zeroId, -5); // down to 0
        await AdjustAsync(client, warehouseId, okId, 10);

        var response = await client.GetAsync("/api/analytics/low-stock");
        response.EnsureSuccessStatusCode();
        var rows = (await response.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()
            .Where(r => r.GetProperty("itemCode").GetString()!.Contains(tag))
            .ToList();

        // Healthy stock filtered out; zero and low remain, thinnest first.
        Assert.Equal(2, rows.Count);
        Assert.Equal(0, rows[0].GetProperty("quantity").GetInt32());
        Assert.Equal($"SKU-ZERO-{tag}", rows[0].GetProperty("itemCode").GetString());
        Assert.Equal(3, rows[1].GetProperty("quantity").GetInt32());

        var zero = rows[0];
        Assert.Equal("Zero item", zero.GetProperty("itemName").GetString());
        Assert.StartsWith("Low WH ", zero.GetProperty("warehouseName").GetString()!);
    }

    [Fact]
    public async Task GetLowStock_RespectsCustomThreshold()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N");
        var warehouseId = await CreateWarehouseAsync(client, tag);
        var itemId = await CreateItemAsync(client, $"SKU-THR-{tag}", "Threshold item");
        await AdjustAsync(client, warehouseId, itemId, 3);

        var strict = await client.GetFromJsonAsync<JsonElement>(
            "/api/analytics/low-stock?threshold=2");
        Assert.DoesNotContain(strict.EnumerateArray(),
            r => r.GetProperty("itemCode").GetString() == $"SKU-THR-{tag}");

        var loose = await client.GetFromJsonAsync<JsonElement>(
            "/api/analytics/low-stock?threshold=3");
        Assert.Contains(loose.EnumerateArray(),
            r => r.GetProperty("itemCode").GetString() == $"SKU-THR-{tag}");
    }

    private async Task<int> CreateWarehouseAsync(HttpClient client, string tag)
    {
        var response = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"Low WH {tag}", location = "Test" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task<int> CreateItemAsync(HttpClient client, string code, string name)
    {
        var response = await client.PostAsJsonAsync(
            "/api/items", new { code, name, basePrice = 10m });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task AdjustAsync(HttpClient client, int warehouseId, int itemId, int quantity)
    {
        var response = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        response.EnsureSuccessStatusCode();
    }
}
