using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ERP.IntegrationTests;

// Stage 22, Step 6: the read-model operations are Admin-only; stock reads stay
// open to WarehouseWorker. 401 (anonymous) and 403 (authenticated non-Admin)
// are asserted separately.
[Collection("integration")]
public class ReadModelAuthTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Anonymous_CannotReadStatusOrRunRebuildOrReconcile()
    {
        var client = _fixture.Client;
        ReadModelTestSupport.Logout(client);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/analytics/read-models/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/analytics/read-models/rebuild", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/analytics/read-models/reconcile", null)).StatusCode);
    }

    [Fact]
    public async Task ManagerAndWarehouseWorker_CannotUseAdminOperations()
    {
        var client = _fixture.Client;

        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/analytics/read-models/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/analytics/read-models/rebuild", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/analytics/read-models/reconcile", null)).StatusCode);

        await ReadModelTestSupport.LoginAsWorkerAsync(_fixture, client);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/analytics/read-models/status")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/analytics/read-models/rebuild", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/analytics/read-models/reconcile", null)).StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_CanStillReadStocksAndMovements()
    {
        var client = _fixture.Client;

        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(client);
        var itemId = await ReadModelTestSupport.CreateItemAsync(client);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 4);

        await ReadModelTestSupport.LoginAsWorkerAsync(_fixture, client);

        var stocks = await client.GetAsync($"/api/stocks/{warehouseId}");
        Assert.Equal(HttpStatusCode.OK, stocks.StatusCode);

        var movements = await client.GetAsync($"/api/stocks/movements?warehouseId={warehouseId}");
        Assert.Equal(HttpStatusCode.OK, movements.StatusCode);
    }

    [Fact]
    public async Task Admin_CanReadStatusAndRunOperations()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsAdminAsync(_fixture, client);

        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/analytics/read-models/status")).StatusCode);

        var rebuild = await client.PostAsJsonAsync(
            "/api/analytics/read-models/rebuild",
            new { projections = new[] { "Items" } });
        Assert.Equal(HttpStatusCode.OK, rebuild.StatusCode);

        var reconcile = await client.PostAsync(
            "/api/analytics/read-models/reconcile", null);
        Assert.Equal(HttpStatusCode.OK, reconcile.StatusCode);
    }
}
