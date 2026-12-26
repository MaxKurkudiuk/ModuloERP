using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Enums;
using ERP.Modules.Finance.Services;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 28 step 3: fiscal receipt issuance against the local ПРРО stub
// (never the real Checkbox / Вчасно.Каса APIs). The trigger is the existing
// OrderStatusChangedCommittedEvent outbox row, which DrainOutboxHandler
// publishes right after the status PATCH, so the receipt exists by the time
// the PATCH response is read.
// Delta-based assertions on the shared container; RCPT- prefixes come from
// the stub's generated receipt numbers.
[Collection("integration")]
public class FiscalReceiptTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private async Task<int> SeedPendingOrderAsync(decimal amount = 1000m)
    {
        // Stage 31 Крок 2 (ADR 0003): fiscalization reads Finance's own
        // committed-order projection, so the order must ride the real event
        // path — a directly seeded sales row has no projection/invoice for
        // Finance to read. The item price carries the receipt amount.
        var client = _fixture.Client;
        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(
            client, $"WH-fisc-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(
            client, $"Товар {tag}", basePrice: amount);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 10);
        var customerId = await _fixture.CreateCustomerAsync($"Фіскалізація {tag}");
        return await ReadModelTestSupport.CreateOrderAsync(
            client, warehouseId, customerId, itemId, 1);
    }

    private async Task AuthorizeAsAdminAsync()
    {
        var token = await _fixture.LoginAsAdminAsync();
        _fixture.Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);
    }

    private async Task MoveToPaidAsync(int orderId)
    {
        var response = await _fixture.Client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = (int)OrderStatus.Paid });
        response.EnsureSuccessStatusCode();
    }

    private async Task<JsonElement> GetReceiptForOrderAsync(int orderId)
    {
        var body = await _fixture.Client.GetFromJsonAsync<JsonElement>(
            $"/api/fiscal/receipts?orderId={orderId}");
        Assert.Equal(1, body.GetProperty("totalCount").GetInt32());
        return body.GetProperty("items")[0];
    }

    [Fact]
    public async Task IssueOnPaid_CreatesSentReceipt()
    {
        await AuthorizeAsAdminAsync();
        var client = _fixture.Client;

        var orderId = await SeedPendingOrderAsync();
        await MoveToPaidAsync(orderId);

        var receipt = await GetReceiptForOrderAsync(orderId);
        Assert.Equal(orderId, receipt.GetProperty("orderId").GetInt32());
        Assert.Equal((int)FiscalProvider.Checkbox, receipt.GetProperty("provider").GetInt32());
        Assert.StartsWith("RCPT-", receipt.GetProperty("receiptNumber").GetString());
        Assert.False(string.IsNullOrWhiteSpace(receipt.GetProperty("fiscalSign").GetString()));
        Assert.Equal((int)FiscalReceiptStatus.Sent, receipt.GetProperty("status").GetInt32());
        Assert.Equal(1000m, receipt.GetProperty("amount").GetDecimal());
        Assert.False(string.IsNullOrWhiteSpace(receipt.GetProperty("sentAt").GetString()));

        // The order itself moved to Paid and stays untouched by fiscalization.
        var order = await client.GetFromJsonAsync<JsonElement>($"/api/orders/{orderId}");
        Assert.Equal((int)OrderStatus.Paid, order.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Issue_LaterTransitionsDoNotDuplicate()
    {
        await AuthorizeAsAdminAsync();
        var client = _fixture.Client;

        var orderId = await SeedPendingOrderAsync();
        await MoveToPaidAsync(orderId);
        var first = await GetReceiptForOrderAsync(orderId);
        var firstId = first.GetProperty("id").GetInt32();

        // Paid -> Shipped is committed too; the handler filters NewStatus ==
        // Paid, so no second receipt may appear.
        var ship = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = (int)OrderStatus.Shipped });
        Assert.Equal(HttpStatusCode.OK, ship.StatusCode);

        var body = await client.GetFromJsonAsync<JsonElement>(
            $"/api/fiscal/receipts?orderId={orderId}");
        Assert.Equal(1, body.GetProperty("totalCount").GetInt32());
        Assert.Equal(firstId, body.GetProperty("items")[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Issue_ReplayedEvent_IsIdempotent()
    {
        await AuthorizeAsAdminAsync();

        var orderId = await SeedPendingOrderAsync();
        await MoveToPaidAsync(orderId);
        var first = await GetReceiptForOrderAsync(orderId);
        var firstId = first.GetProperty("id").GetInt32();

        // There is no HTTP issue endpoint (issuance is event-driven only);
        // prove the service-level idempotency pre-check with a direct call.
        using var scope = _fixture.Factory.Services.CreateScope();
        var fiscal = scope.ServiceProvider.GetRequiredService<IFiscalService>();
        var again = await fiscal.IssueReceiptAsync(orderId);
        Assert.Equal(firstId, again.Id);

        using var dbScope = _fixture.Factory.Services.CreateScope();
        var db = dbScope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        Assert.Equal(1, await db.FiscalReceipts.CountAsync(r => r.OrderId == orderId));
    }

    [Fact]
    public async Task Issue_ProviderFailure_DoesNotBlockOrder_StoresFailedReceipt()
    {
        await AuthorizeAsAdminAsync();
        var client = _fixture.Client;

        var orderId = await SeedPendingOrderAsync();

        _fixture.FiscalStub.RejectIssues = true;
        try
        {
            // The status transition succeeds: fiscalization never blocks it.
            await MoveToPaidAsync(orderId);

            var receipt = await GetReceiptForOrderAsync(orderId);
            Assert.Equal((int)FiscalReceiptStatus.Failed, receipt.GetProperty("status").GetInt32());
            Assert.Equal(JsonValueKind.Null, receipt.GetProperty("receiptNumber").ValueKind);
            Assert.False(string.IsNullOrWhiteSpace(receipt.GetProperty("errorMessage").GetString()));
        }
        finally
        {
            _fixture.FiscalStub.RejectIssues = false;
        }

        var order = await client.GetFromJsonAsync<JsonElement>($"/api/orders/{orderId}");
        Assert.Equal((int)OrderStatus.Paid, order.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Reissue_FailedReceipt_BecomesSent()
    {
        await AuthorizeAsAdminAsync();
        var client = _fixture.Client;

        var orderId = await SeedPendingOrderAsync();
        _fixture.FiscalStub.RejectIssues = true;
        int receiptId;
        try
        {
            await MoveToPaidAsync(orderId);
            receiptId = (await GetReceiptForOrderAsync(orderId)).GetProperty("id").GetInt32();
        }
        finally
        {
            _fixture.FiscalStub.RejectIssues = false;
        }

        var response = await client.PostAsync($"/api/fiscal/receipts/{receiptId}/reissue", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((int)FiscalReceiptStatus.Sent, body.GetProperty("status").GetInt32());
        Assert.StartsWith("RCPT-", body.GetProperty("receiptNumber").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("errorMessage").ValueKind);
    }

    [Fact]
    public async Task Reissue_ProviderStillDown_StaysFailed()
    {
        await AuthorizeAsAdminAsync();
        var client = _fixture.Client;

        var orderId = await SeedPendingOrderAsync();
        _fixture.FiscalStub.RejectIssues = true;
        try
        {
            await MoveToPaidAsync(orderId);
            var receiptId = (await GetReceiptForOrderAsync(orderId)).GetProperty("id").GetInt32();

            // The stub is stateless, so the reissue attempt keeps failing too.
            var response = await client.PostAsync($"/api/fiscal/receipts/{receiptId}/reissue", null);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);

            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((int)FiscalReceiptStatus.Failed, body.GetProperty("status").GetInt32());
            Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("errorMessage").GetString()));
        }
        finally
        {
            _fixture.FiscalStub.RejectIssues = false;
        }
    }

    [Fact]
    public async Task Reissue_NonFailedReceipt_Returns400()
    {
        await AuthorizeAsAdminAsync();
        var client = _fixture.Client;

        var orderId = await SeedPendingOrderAsync();
        await MoveToPaidAsync(orderId);
        var receiptId = (await GetReceiptForOrderAsync(orderId)).GetProperty("id").GetInt32();

        // A Sent document must never be re-sent: 400, not a duplicate.
        var response = await client.PostAsync($"/api/fiscal/receipts/{receiptId}/reissue", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Reissue_UnknownReceipt_Returns404()
    {
        await AuthorizeAsAdminAsync();

        var response = await _fixture.Client.PostAsync("/api/fiscal/receipts/999999/reissue", null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetReceipts_FiltersAndPaginates()
    {
        await AuthorizeAsAdminAsync();
        var client = _fixture.Client;

        var orderId1 = await SeedPendingOrderAsync(800m);
        var orderId2 = await SeedPendingOrderAsync(1200m);
        await MoveToPaidAsync(orderId1);
        await MoveToPaidAsync(orderId2);

        var receipt1 = await GetReceiptForOrderAsync(orderId1);
        var receipt2 = await GetReceiptForOrderAsync(orderId2);

        // Filter by provider: every receipt of the run is Checkbox.
        var byProvider = await client.GetFromJsonAsync<JsonElement>(
            $"/api/fiscal/receipts?provider={(int)FiscalProvider.Checkbox}&pageSize=100");
        Assert.Contains(byProvider.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == receipt1.GetProperty("id").GetInt32());
        Assert.Contains(byProvider.GetProperty("items").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == receipt2.GetProperty("id").GetInt32());

        // Filter by the other provider: nothing may exist.
        var byOtherProvider = await client.GetFromJsonAsync<JsonElement>(
            $"/api/fiscal/receipts?provider={(int)FiscalProvider.VchasnoCasa}");
        Assert.Equal(0, byOtherProvider.GetProperty("totalCount").GetInt32());

        // Filter by amount-bearing order + paging metadata (delta-safe: the
        // shared container may hold other suites' receipts too).
        var page = await client.GetFromJsonAsync<JsonElement>("/api/fiscal/receipts?pageSize=1");
        Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.True(page.GetProperty("totalCount").GetInt32() >= 2);
        Assert.Equal(1, page.GetProperty("page").GetInt32());

        // Details endpoint mirrors the row.
        var details = await client.GetFromJsonAsync<JsonElement>(
            $"/api/fiscal/receipts/{receipt1.GetProperty("id").GetInt32()}");
        Assert.Equal(800m, details.GetProperty("amount").GetDecimal());
    }

    [Fact]
    public async Task GetReceipt_UnknownId_Returns404()
    {
        await AuthorizeAsAdminAsync();

        var response = await _fixture.Client.GetAsync("/api/fiscal/receipts/999999");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
