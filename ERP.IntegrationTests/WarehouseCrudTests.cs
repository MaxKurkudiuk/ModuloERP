using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

[Collection("integration")]
public class WarehouseCrudTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task UpdateWarehouse_AsManager_RenamesWarehouse()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var id = await CreateWarehouseAsync(client, $"WH upd {Guid.NewGuid():N}");

        var update = await client.PutAsJsonAsync(
            $"/api/warehouses/{id}", new { name = $"WH renamed {Guid.NewGuid():N}", location = "Lviv" });

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        var body = await update.Content.ReadFromJsonAsync<JsonElement>();
        Assert.StartsWith("WH renamed", body.GetProperty("name").GetString());
        Assert.Equal("Lviv", body.GetProperty("location").GetString());
    }

    [Fact]
    public async Task UpdateWarehouse_UnknownId_Returns404()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var update = await client.PutAsJsonAsync(
            "/api/warehouses/999999", new { name = "Ghost WH", location = "Nowhere" });

        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
    }

    [Fact]
    public async Task UpdateWarehouse_DuplicateName_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var taken = $"WH taken {Guid.NewGuid():N}";
        await CreateWarehouseAsync(client, taken);
        var id = await CreateWarehouseAsync(client, $"WH other {Guid.NewGuid():N}");

        var update = await client.PutAsJsonAsync(
            $"/api/warehouses/{id}", new { name = taken, location = "Kyiv" });

        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
    }

    [Fact]
    public async Task UpdateWarehouse_GibberishName_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var id = await CreateWarehouseAsync(client, $"WH gib {Guid.NewGuid():N}");

        var update = await client.PutAsJsonAsync(
            $"/api/warehouses/{id}", new { name = "qweqwe", location = "Kyiv" });

        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
    }

    [Fact]
    public async Task CreateWarehouse_DuplicateName_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var name = $"WH dup {Guid.NewGuid():N}";
        var first = await client.PostAsJsonAsync(
            "/api/warehouses", new { name, location = "Kyiv" });
        first.EnsureSuccessStatusCode();

        var second = await client.PostAsJsonAsync(
            "/api/warehouses", new { name, location = "Kyiv" });

        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
    }

    [Fact]
    public async Task DeleteWarehouse_Empty_Returns204AndRemovesRow()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var id = await CreateWarehouseAsync(client, $"WH del {Guid.NewGuid():N}");

        var delete = await client.DeleteAsync($"/api/warehouses/{id}");

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/warehouses/{id}")).StatusCode);
    }

    [Fact]
    public async Task DeleteWarehouse_WithStock_Returns400AndKeepsRow()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Arrange: warehouse with a zero-quantity row must be deletable,
        // so put 1 unit on stock via a throwaway item + adjust.
        var id = await CreateWarehouseAsync(client, $"WH stocked {Guid.NewGuid():N}");
        var itemId = await CreateItemAsync($"STOCK-DEL-{Guid.NewGuid():N}");
        var adjust = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId = id, itemId, quantity = 1 });
        adjust.EnsureSuccessStatusCode();

        var delete = await client.DeleteAsync($"/api/warehouses/{id}");

        Assert.Equal(HttpStatusCode.BadRequest, delete.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/warehouses/{id}")).StatusCode);
    }

    [Fact]
    public async Task DeleteWarehouse_UnknownId_Returns404()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var delete = await client.DeleteAsync("/api/warehouses/999999");

        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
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
        var core = scope.ServiceProvider.GetRequiredService<ERP.Core.Data.CoreDbContext>();
        var item = new ERP.Core.Entities.CoreItem
        {
            Code = code,
            Name = "Delete-guard item",
            Type = "Product",
            BasePrice = 10m,
        };
        core.Items.Add(item);
        await core.SaveChangesAsync();
        return item.Id;
    }
}
