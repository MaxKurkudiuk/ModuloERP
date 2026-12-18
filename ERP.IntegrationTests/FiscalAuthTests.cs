using System.Net;
using System.Net.Http.Headers;

namespace ERP.IntegrationTests;

// Stage 28 step 3: fiscal auth matrix - the receipts API is Admin-only
// (narrower than delivery's Admin/Manager): anonymous 401, Manager and
// WarehouseWorker 403, Admin full access.
[Collection("integration")]
public class FiscalAuthTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Anonymous_FiscalEndpoints_Return401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/fiscal/receipts")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/fiscal/receipts/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/fiscal/receipts/1/reissue", null)).StatusCode);
    }

    [Fact]
    public async Task ManagerAndWarehouseWorker_FiscalEndpoints_Return403()
    {
        var client = _fixture.Client;

        var managerToken = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/fiscal/receipts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/fiscal/receipts/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/fiscal/receipts/999999/reissue", null)).StatusCode);

        var workerToken = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/fiscal/receipts")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/fiscal/receipts/999999/reissue", null)).StatusCode);
    }

    [Fact]
    public async Task Admin_CanUseFiscalEndpoints()
    {
        var client = _fixture.Client;

        var adminToken = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/fiscal/receipts")).StatusCode);
        // Past authorization, an unknown id is a 404 (not a 403).
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync("/api/fiscal/receipts/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsync("/api/fiscal/receipts/999999/reissue", null)).StatusCode);
    }
}
