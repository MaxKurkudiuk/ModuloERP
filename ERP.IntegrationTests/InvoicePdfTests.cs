using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Finance.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 27, Step 2: GET /api/finance/invoices/{id}/pdf renders the invoice
// snapshot as a PDF. Delta-based (shared container), unique prefixes.
[Collection("integration")]
public class InvoicePdfTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task GetInvoicePdf_ExistingInvoice_ReturnsPdfFile()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var invoiceId = await CreateInvoiceViaOrderAsync();

        var response = await client.GetAsync($"/api/finance/invoices/{invoiceId}/pdf");
        response.EnsureSuccessStatusCode();

        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.NotEmpty(bytes);
        // PDF magic number: "%PDF".
        Assert.Equal("%PDF", Encoding.ASCII.GetString(bytes, 0, 4));

        var disposition = response.Content.Headers.ContentDisposition?.ToString() ?? string.Empty;
        Assert.Contains($"invoice-{invoiceId}.pdf", disposition);
    }

    [Fact]
    public async Task GetInvoicePdf_UnknownInvoice_Returns404()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Invoice ids grow from 1; 999999 can never exist in the test run.
        var response = await client.GetAsync("/api/finance/invoices/999999/pdf");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetInvoicePdf_WarehouseWorker_Returns403()
    {
        var client = _fixture.Client;
        var managerToken = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", managerToken);

        var invoiceId = await CreateInvoiceViaOrderAsync();

        // The same invoice is Admin/Manager-only; the worker role must be refused.
        var workerToken = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", workerToken);

        var response = await client.GetAsync($"/api/finance/invoices/{invoiceId}/pdf");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// Runs the full order flow (item + warehouse + stock + customer + order)
    /// and returns the id of the invoice the OrderCommittedEvent created.
    /// </summary>
    private async Task<int> CreateInvoiceViaOrderAsync()
    {
        var client = _fixture.Client;
        var tag = Guid.NewGuid().ToString("N");

        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"SKU-PDF-{tag}",
                Name = "PDF test item",
                Type = "Product",
                BasePrice = 100m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var wh = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"PDF WH {tag}", location = "Test" });
        wh.EnsureSuccessStatusCode();
        var warehouseId = (await wh.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stock = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });
        stock.EnsureSuccessStatusCode();

        var customerId = await _fixture.CreateCustomerAsync($"Іван {Guid.NewGuid():N}");
        var order = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 2 } },
        });
        order.EnsureSuccessStatusCode();
        var orderId = (await order.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        using var scope2 = _fixture.Factory.Services.CreateScope();
        var finance = scope2.ServiceProvider.GetRequiredService<FinanceDbContext>();
        return await finance.Invoices
            .Where(i => i.OrderId == orderId)
            .Select(i => i.Id)
            .SingleAsync();
    }
}
