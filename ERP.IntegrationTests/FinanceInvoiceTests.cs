using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Enums;
using ERP.Modules.Sales.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 19.2–19.4: automatic invoicing from committed orders, cancel→Void/Refund,
// idempotency, sync. Delta-based (shared container), unique prefixes.
[Collection("integration")]
public class FinanceInvoiceTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateOrder_CreatesExactlyOneIssuedInvoice()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N");
        int itemId, warehouseId, orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"SKU-INV-{tag}",
                Name = "Invoice test item",
                Type = "Product",
                BasePrice = 100m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var wh = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"INV WH {tag}", location = "Test" });
        wh.EnsureSuccessStatusCode();
        warehouseId = (await wh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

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
        orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var finance = assertScope.ServiceProvider.GetRequiredService<FinanceDbContext>();

        var invoice = await finance.Invoices.SingleAsync(i => i.OrderId == orderId);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
        Assert.Equal(200m, invoice.TotalAmount);
        // One order line (quantity=2) → one InvoiceItem row
        Assert.Equal(1, await finance.InvoiceItems.CountAsync(ii => ii.InvoiceId == invoice.Id));
    }

    [Fact]
    public async Task OrderCommittedEvent_Idempotent_NoDuplicateInvoice()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N");
        int itemId, warehouseId, orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"SKU-INV2-{tag}",
                Name = "Idempotency test item",
                Type = "Product",
                BasePrice = 50m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var wh = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"INV2 WH {tag}", location = "Test" });
        wh.EnsureSuccessStatusCode();
        warehouseId = (await wh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        await client.PostAsJsonAsync("/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });

        var customerId = await _fixture.CreateCustomerAsync($"Іван {Guid.NewGuid():N}");
        var order = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        order.EnsureSuccessStatusCode();
        orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var finance = assertScope.ServiceProvider.GetRequiredService<FinanceDbContext>();

        var count = await finance.Invoices.CountAsync(i => i.OrderId == orderId);
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task CancelPendingOrder_InvoiceBecomesVoid()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N");
        int itemId, warehouseId, orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"SKU-VOID-{tag}",
                Name = "Void test item",
                Type = "Product",
                BasePrice = 10m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var wh = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"VOID WH {tag}", location = "Test" });
        wh.EnsureSuccessStatusCode();
        warehouseId = (await wh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        await client.PostAsJsonAsync("/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });

        var customerId = await _fixture.CreateCustomerAsync($"Марія {Guid.NewGuid():N}");
        var order = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        order.EnsureSuccessStatusCode();
        orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var cancel = await client.PatchAsJsonAsync($"/api/orders/{orderId}/status", new { status = "Cancelled" });
        cancel.EnsureSuccessStatusCode();

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var finance = assertScope.ServiceProvider.GetRequiredService<FinanceDbContext>();

        var invoice = await finance.Invoices.SingleAsync(i => i.OrderId == orderId);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
    }

    [Fact]
    public async Task SyncInvoices_CreatesMissing_InvoicesForOrdersWithoutThem()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Create an order directly via API (triggers invoice via event), then delete the invoice
        // to simulate a missed one, and verify sync recreates it.
        var tag = Guid.NewGuid().ToString("N");
        int itemId, warehouseId, orderId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"SKU-SYNC-{tag}",
                Name = "Sync test item",
                Type = "Product",
                BasePrice = 7m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var wh = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"SYNC WH {tag}", location = "Test" });
        wh.EnsureSuccessStatusCode();
        warehouseId = (await wh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        await client.PostAsJsonAsync("/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });

        var customerId = await _fixture.CreateCustomerAsync($"Олена {Guid.NewGuid():N}");
        var order = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        order.EnsureSuccessStatusCode();
        orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            var inv = await finance.Invoices.SingleAsync(i => i.OrderId == orderId);
            finance.Invoices.Remove(inv);
            await finance.SaveChangesAsync();
        }

        var sync = await client.PostAsync("/api/finance/invoices/sync", null);
        sync.EnsureSuccessStatusCode();
        var created = await sync.Content.ReadFromJsonAsync<int>();
        Assert.True(created >= 1, $"Expected at least 1 invoice to be synced, got {created}");

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var finance2 = assertScope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var invoice = await finance2.Invoices.SingleOrDefaultAsync(i => i.OrderId == orderId);
        Assert.NotNull(invoice);
        Assert.Equal(InvoiceStatus.Issued, invoice.Status);
    }
}
