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

// Stage 19.4: NBU exchange rates, currency conversion in AmountBase.
[Collection("integration")]
public class FinanceRateTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task MissingRate_Returns400()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.GetAsync("/api/finance/rates/XXX?date=2026-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task SeedRate_GetRate_ReturnsCachedValue()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            finance.CurrencyRates.Add(new ERP.Modules.Finance.Entities.CurrencyRate
            {
                CurrencyCode = "USD",
                Rate = 40.5m,
                EffectiveDate = new DateTime(2026, 1, 15),
                Source = "NBU",
                FetchedAt = DateTime.UtcNow,
            });
            await finance.SaveChangesAsync();
        }

        var rate = await client.GetFromJsonAsync<decimal>(
            "/api/finance/rates/USD?date=2026-01-15");
        Assert.Equal(40.5m, rate);
    }

    [Fact]
    public async Task LatestKnownRate_OnOrBeforeDate()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            finance.CurrencyRates.Add(new ERP.Modules.Finance.Entities.CurrencyRate
            {
                CurrencyCode = "EUR",
                Rate = 42.0m,
                EffectiveDate = new DateTime(2026, 1, 10),
                Source = "NBU",
                FetchedAt = DateTime.UtcNow,
            });
            await finance.SaveChangesAsync();
        }

        // Request for 2026-01-12 should fall back to 2026-01-10 rate.
        var rate = await client.GetFromJsonAsync<decimal>(
            "/api/finance/rates/EUR?date=2026-01-12");
        Assert.Equal(42.0m, rate);
    }

    [Fact]
    public async Task GetRates_ListReturnsCachedRates()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            finance.CurrencyRates.Add(new ERP.Modules.Finance.Entities.CurrencyRate
            {
                CurrencyCode = "PLN",
                Rate = 10.0m,
                EffectiveDate = new DateTime(2026, 1, 1),
                Source = "NBU",
                FetchedAt = DateTime.UtcNow,
            });
            await finance.SaveChangesAsync();
        }

        var list = await client.GetFromJsonAsync<JsonElement>(
            "/api/finance/rates?currencyCode=PLN");
        Assert.True(list.GetProperty("totalCount").GetInt32() >= 1);
    }

    [Fact]
    public async Task ExpenseInForeignCurrency_AmountBaseConverted()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Seed USD rate first.
        using (var rateScope = _fixture.Factory.Services.CreateScope())
        {
            var rateDb = rateScope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            rateDb.CurrencyRates.Add(new ERP.Modules.Finance.Entities.CurrencyRate
            {
                CurrencyCode = "USD",
                Rate = 40.0m,
                EffectiveDate = new DateTime(2026, 1, 1),
                Source = "NBU",
                FetchedAt = DateTime.UtcNow,
            });
            await rateDb.SaveChangesAsync();
        }

        // 10 USD * 40 = 400 UAH AmountBase.
        var tx = await client.PostAsJsonAsync("/api/finance/transactions", new
        {
            type = "Expense",
            category = "Rent",
            amount = 10m,
            currency = "USD",
            exchangeRate = 40m,
            description = "USD rent",
        });
        tx.EnsureSuccessStatusCode();

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var assertDb = assertScope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var created = await assertDb.FinancialTransactions
            .Where(t => t.Description == "USD rent")
            .SingleAsync();
        Assert.Equal(400m, created.AmountBase);
        Assert.Equal(40m, created.ExchangeRate);
    }
}
