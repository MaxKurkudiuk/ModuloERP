using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ERP.Modules.Delivery.Enums;

namespace ERP.IntegrationTests;

// Stage 28 step 2: delivery auth matrix - anonymous 401, WarehouseWorker 403
// on read and write, Manager/Admin full access. The worker test points at a
// real seeded order so the 403 is provably the role gate, not a missing row.
[Collection("integration")]
public class DeliveryAuthTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Anonymous_DeliveryEndpoints_Return401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/delivery/shipments")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/delivery/shipments/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/delivery/providers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/delivery/shipments", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/delivery/shipments/1/sync", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/delivery/sync-all", null)).StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_DeliveryEndpoints_Return403()
    {
        var client = _fixture.Client;

        // A manager seeds a real order + shipment-free state so the worker's
        // 403 cannot be a 404 in disguise.
        var managerToken = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        var customerId = await _fixture.CreateCustomerAsync($"Auth {Guid.NewGuid():N}");
        var orderId = await _fixture.SeedSalesOrderAsync(customerId, 500m);

        var workerToken = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/delivery/shipments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/delivery/providers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/delivery/shipments", new
            {
                orderId,
                providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta),
                senderCity = "Львів",
                recipientCity = "Київ",
                recipientAddress = "вул. Хрещатик, 1",
                recipientPhone = "+380501112233",
                weightKg = 1m,
                cost = 100m,
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/delivery/shipments/999999/sync", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/delivery/sync-all", null)).StatusCode);
    }

    [Fact]
    public async Task ManagerAndAdmin_CanUseDeliveryEndpoints()
    {
        var client = _fixture.Client;

        var managerToken = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/delivery/shipments")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/delivery/providers")).StatusCode);

        var adminToken = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/delivery/shipments")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/delivery/providers")).StatusCode);
    }
}
