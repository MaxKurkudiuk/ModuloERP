using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.3 follow-up: Sales had no auth coverage. These tests pin the
// documented policy (Stage 10 + Stage 21): order reads are open to every
// authenticated user because the order list is company-wide by design and
// warehouse staff fulfil orders; status changes stay behind Admin/Manager;
// anonymous callers get 401 everywhere. The read test deliberately reads an
// order created by a different user - that is the policy, not a leak, and it
// is the only place it is asserted.
[Collection("integration")]
public class SalesAuthTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Anonymous_SalesEndpoints_Return401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/orders")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/orders/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/orders", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PatchAsJsonAsync("/api/orders/1/status", new { status = 1 })).StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_CanReadAnyOrder_ButCannotChangeStatus()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var (itemId, warehouseId, customerId) = await SeedAsync();
        var orderId = await CreateOrderAsync(client, warehouseId, customerId, itemId);

        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Reads are company-wide: the worker must be able to see the order they
        // pick and pack, even though a Manager created it.
        var list = await client.GetAsync("/api/orders");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var detail = await client.GetAsync($"/api/orders/{orderId}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var body = await detail.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("id").GetInt32());

        // ...but the status transition is the role gate, not an ownership check.
        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 }); // Paid
        Assert.Equal(HttpStatusCode.Forbidden, patch.StatusCode);

        // The forbidden call must not have moved the order.
        var unchanged = await client.GetFromJsonAsync<JsonElement>($"/api/orders/{orderId}");
        Assert.Equal(0, unchanged.GetProperty("status").GetInt32()); // Pending
    }

    [Fact]
    public async Task Manager_CanChangeOrderStatus()
    {
        var client = _fixture.Client;
        await AuthenticateAsManagerAsync(client);

        var (itemId, warehouseId, customerId) = await SeedAsync();
        var orderId = await CreateOrderAsync(client, warehouseId, customerId, itemId);

        var patch = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 1 }); // Paid

        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        var body = await patch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(orderId, body.GetProperty("id").GetInt32());
        Assert.Equal(1, body.GetProperty("status").GetInt32()); // Paid
    }

    private async Task AuthenticateAsManagerAsync(HttpClient client)
    {
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task<int> CreateOrderAsync(
        HttpClient client, int warehouseId, int customerId, int itemId)
    {
        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task<(int ItemId, int WarehouseId, int CustomerId)> SeedAsync()
    {
        var client = _fixture.Client;

        using var scope = _fixture.Factory.Services.CreateScope();
        var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var item = new CoreItem
        {
            Code = $"AUTH-{Guid.NewGuid():N}",
            Name = "Sales auth test item",
            Type = "Product",
            BasePrice = 100m,
        };
        core.Items.Add(item);
        await core.SaveChangesAsync();

        var warehouse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"AUTH WH {Guid.NewGuid():N}", location = "Test" });
        warehouse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stock = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId = item.Id, quantity = 5 });
        stock.EnsureSuccessStatusCode();

        var customerId = await _fixture.CreateCustomerAsync($"Клієнт доступу {Guid.NewGuid():N}");
        return (item.Id, warehouseId, customerId);
    }
}
