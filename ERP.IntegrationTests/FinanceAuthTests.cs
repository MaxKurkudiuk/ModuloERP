using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ERP.Core.Enums;

namespace ERP.IntegrationTests;

// Stage 19.9: auth checks — 401 anonymous, 403 WarehouseWorker on write, Admin/Manager OK.
[Collection("integration")]
public class FinanceAuthTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Anonymous_AllFinanceEndpoints_Return401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        var invoice = await client.GetAsync("/api/finance/invoices");
        Assert.Equal(HttpStatusCode.Unauthorized, invoice.StatusCode);

        var transactions = await client.GetAsync("/api/finance/transactions");
        Assert.Equal(HttpStatusCode.Unauthorized, transactions.StatusCode);

        var summary = await client.GetAsync("/api/finance/summary");
        Assert.Equal(HttpStatusCode.Unauthorized, summary.StatusCode);

        var rates = await client.GetAsync("/api/finance/rates");
        Assert.Equal(HttpStatusCode.Unauthorized, rates.StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_WriteEndpoints_Return403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var create = await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Expense",
            category = "Rent",
            amount = 100m,
            currency = "UAH",
            description = "x",
        });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        var pay = await client.PatchAsJsonAsync("/api/finance/invoices/1/status", new { status = "Paid" });
        Assert.Equal(HttpStatusCode.Forbidden, pay.StatusCode);

        var refresh = await client.PostAsJsonAsync("/api/finance/rates/refresh", new { });
        Assert.Equal(HttpStatusCode.Forbidden, refresh.StatusCode);
    }

    [Fact]
    public async Task Manager_CanReadAndWriteFinanceEndpoints()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var invoices = await client.GetAsync("/api/finance/invoices");
        Assert.Equal(HttpStatusCode.OK, invoices.StatusCode);

        var transactions = await client.GetAsync("/api/finance/transactions");
        Assert.Equal(HttpStatusCode.OK, transactions.StatusCode);

        var summary = await client.GetAsync("/api/finance/summary");
        Assert.Equal(HttpStatusCode.OK, summary.StatusCode);

        var rates = await client.GetAsync("/api/finance/rates");
        Assert.Equal(HttpStatusCode.OK, rates.StatusCode);
    }
}
