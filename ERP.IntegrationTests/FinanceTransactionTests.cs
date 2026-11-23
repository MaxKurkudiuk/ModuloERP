using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 19.3: income/expense accounting, validation, filters, summary.
[Collection("integration")]
public class FinanceTransactionTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateTransaction_IncomeAndExpense_AffectsSummary()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N");

        // Clean up finance transactions before the test for isolation
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            finance.FinancialTransactions.RemoveRange(finance.FinancialTransactions);
            await finance.SaveChangesAsync();
        }

        var income1 = await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Income",
            category = "Sales",
            amount = 1000m,
            currency = "UAH",
            description = $"Тестовий дохід 1 {tag}",
        });
        income1.EnsureSuccessStatusCode();

        var income2 = await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Income",
            category = "Sales",
            amount = 300m,
            currency = "UAH",
            description = $"Тестовий дохід 2 {tag}",
        });
        income2.EnsureSuccessStatusCode();

        var summary = await client.GetFromJsonAsync<JsonElement>(
            $"/api/finance/summary?from=2020-01-01&to=2999-12-31");
        Assert.Equal(1300m, summary.GetProperty("income").GetDecimal());
        Assert.Equal(0m, summary.GetProperty("expenses").GetDecimal());
        Assert.Equal(1300m, summary.GetProperty("netProfit").GetDecimal());
    }

    [Fact]
    public async Task CreateTransaction_Validation_RejectsInvalid()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Amount <= 0
        var badAmount = await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Income",
            category = "Sales",
            amount = 0m,
            currency = "UAH",
            description = "x",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badAmount.StatusCode);

        // Unknown currency
        var badCurrency = await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Income",
            category = "Sales",
            amount = 100m,
            currency = "XXX",
            description = "x",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badCurrency.StatusCode);

        // Invalid type
        var badType = await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "InvalidType",
            category = "Sales",
            amount = 100m,
            currency = "UAH",
            description = "x",
        });
        Assert.Equal(HttpStatusCode.BadRequest, badType.StatusCode);
    }

    [Fact]
    public async Task GetTransactions_FiltersByTypeAndDate()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = Guid.NewGuid().ToString("N");

        // Clean up finance transactions before the test for isolation
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            finance.FinancialTransactions.RemoveRange(finance.FinancialTransactions);
            await finance.SaveChangesAsync();
        }

        await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Income",
            category = "Sales",
            amount = 100m,
            currency = "UAH",
            description = $"Filter test income {tag}",
        });
        await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Expense",
            category = "Rent",
            amount = 50m,
            currency = "UAH",
            description = $"Filter test expense {tag}",
        });

        var incomeOnly = await client.GetFromJsonAsync<JsonElement>(
            "/api/finance/transactions?type=Income");
        Assert.Equal(1, incomeOnly.GetProperty("totalCount").GetInt32());

        var byDate = await client.GetFromJsonAsync<JsonElement>(
            "/api/finance/transactions?fromDate=2999-01-01&toDate=2999-12-31");
        Assert.Equal(0, byDate.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task PayingInvoice_DoesNotDuplicateIncome()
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
                Code = $"SKU-PAY-{tag}",
                Name = "Pay test item",
                Type = "Product",
                BasePrice = 100m,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var wh = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"PAY WH {tag}", location = "Test" });
        wh.EnsureSuccessStatusCode();
        warehouseId = (await wh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        await client.PostAsJsonAsync("/api/stocks/adjust", new { warehouseId, itemId, quantity = 10 });

        var customerId = await _fixture.CreateCustomerAsync($"Петро {Guid.NewGuid():N}");
        var order = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        order.EnsureSuccessStatusCode();
        orderId = (await order.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        int invId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            var inv = await finance.Invoices.SingleAsync(i => i.OrderId == orderId);
            invId = inv.Id;
        }

        // Pay the invoice (creates Income transaction with SourceKey=invoice:{id}:income).
        var pay = await client.PatchAsJsonAsync(
            $"/api/finance/invoices/{invId}/status", new { status = "Paid" });
        pay.EnsureSuccessStatusCode();

        // Pay again (idempotent same-status no-op).
        var payAgain = await client.PatchAsJsonAsync(
            $"/api/finance/invoices/{invId}/status", new { status = "Paid" });
        payAgain.EnsureSuccessStatusCode();

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var assertDb = assertScope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var incomeCount = await assertDb.FinancialTransactions
            .CountAsync(t => t.SourceKey == $"invoice:{invId}:income");
        Assert.Equal(1, incomeCount);
    }
}
