using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.4: manual loyalty adjustments and the ledger they write.
// The order-driven Earn/Redeem entries arrive in Step 5; this class pins the
// Admin-only adjustment path, the balance guard and the ledger contract.
[Collection("integration")]
public class CrmLoyaltyTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Adjust_Credit_UpdatesBalanceAndLedger()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Бонус {Guid.NewGuid():N}");

        var response = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/points/adjust",
            new { points = 100, reason = "Бонус за відгук" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(100, body.GetProperty("appliedPoints").GetInt32());
        Assert.Equal(100, body.GetProperty("pointsBalance").GetInt32());
        Assert.Equal(100, body.GetProperty("totalEarned").GetInt32());
        Assert.Equal(0, body.GetProperty("totalRedeemed").GetInt32());

        var ledger = await GetLedgerAsync(client, customerId);
        var entry = Assert.Single(ledger.GetProperty("transactions").EnumerateArray());
        Assert.Equal(100, entry.GetProperty("points").GetInt32());
        Assert.Contains("Бонус за відгук", entry.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Adjust_Debit_UpdatesTotalRedeemed()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Списання {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Bronze, pointsBalance: 100);

        var response = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/points/adjust",
            new { points = -40, reason = "Корекція залишку" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(-40, body.GetProperty("appliedPoints").GetInt32());
        Assert.Equal(60, body.GetProperty("pointsBalance").GetInt32());
        Assert.Equal(40, body.GetProperty("totalRedeemed").GetInt32());
    }

    [Fact]
    public async Task Adjust_BelowZero_Returns400_AndWritesNothing()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Мінус {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Bronze, pointsBalance: 10);

        var response = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/points/adjust",
            new { points = -50, reason = "Забагато" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var account = await db.LoyaltyAccounts.AsNoTracking()
            .SingleAsync(a => a.CustomerId == customerId);
        var ledgerCount = await db.LoyaltyTransactions.AsNoTracking()
            .CountAsync(t => t.CustomerId == customerId);

        Assert.Equal(10, account.PointsBalance);
        Assert.Equal(0, ledgerCount);
    }

    [Fact]
    public async Task Adjust_InvalidPayload_Returns400()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync();

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/points/adjust",
                new { points = 0, reason = "Нуль" })).StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/points/adjust",
                new { points = 10, reason = "" })).StatusCode);
    }

    [Fact]
    public async Task Adjust_AsManagerOrWorker_Returns403()
    {
        var client = _fixture.Client;
        var customerId = await _fixture.CreateCustomerAsync();

        var managerToken = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", managerToken);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/points/adjust",
                new { points = 10, reason = "Спроба" })).StatusCode);

        var workerToken = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", workerToken);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/points/adjust",
                new { points = 10, reason = "Спроба" })).StatusCode);
    }

    [Fact]
    public async Task Adjust_UnknownCustomer_Returns404()
    {
        var client = await AdminClientAsync();

        var response = await client.PostAsJsonAsync(
            "/api/crm/customers/999999/points/adjust",
            new { points = 10, reason = "Немає клієнта" });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetLoyalty_ReturnsLedgerNewestFirst()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Історія {Guid.NewGuid():N}");

        (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/points/adjust",
            new { points = 50, reason = "Перше" })).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/points/adjust",
            new { points = -20, reason = "Друге" })).EnsureSuccessStatusCode();

        var ledger = await GetLedgerAsync(client, customerId);
        var rows = ledger.GetProperty("transactions").EnumerateArray().ToList();

        Assert.Equal(2, rows.Count);
        Assert.Equal(-20, rows[0].GetProperty("points").GetInt32());
        Assert.Equal(50, rows[1].GetProperty("points").GetInt32());
        Assert.Equal(30, ledger.GetProperty("pointsBalance").GetInt32());
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> GetLedgerAsync(HttpClient client, int customerId) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers/{customerId}/loyalty");
}
