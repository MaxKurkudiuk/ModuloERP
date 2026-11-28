using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Enums;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.5: POST /api/crm/customers/reconcile repairs the CustomerOrders
// projection from sales."Orders" and recalculates metrics. It must never write
// loyalty rows - differences are reported for a manual points/adjust.
[Collection("integration")]
public class CrmReconciliationTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Reconcile_CreatesMissingProjection_AndRecalculatesMetrics()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Пропущено {Guid.NewGuid():N}");

        // A Paid order CRM never saw: no projection, no metrics.
        await _fixture.SeedSalesOrderAsync(
            customerId, 12_000m, OrderStatus.Paid, DateTime.UtcNow.AddDays(-5));

        var before = await GetCardAsync(client, customerId);
        Assert.Equal(0m, before.GetProperty("totalSpent").GetDecimal());
        Assert.Equal(0, before.GetProperty("ordersCount").GetInt32());

        var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(result.GetProperty("scanned").GetInt32() >= 1);
        Assert.True(result.GetProperty("created").GetInt32() >= 1);

        var after = await GetCardAsync(client, customerId);
        Assert.Equal(12_000m, after.GetProperty("totalSpent").GetDecimal());
        Assert.Equal(1, after.GetProperty("ordersCount").GetInt32());
        Assert.Equal(1, after.GetProperty("loyalty").GetProperty("tier").GetInt32()); // Silver
    }

    [Fact]
    public async Task Reconcile_ReportsPointsDiscrepancy_WithoutTouchingLedger()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Розбіжність {Guid.NewGuid():N}");

        // The order says 10 points were spent, but no Redeem row exists.
        await _fixture.SeedSalesOrderAsync(
            customerId, 500m, OrderStatus.Paid, pointsRedeemed: 10);

        var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(result.GetProperty("discrepancies").GetInt32() >= 1);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var ledgerRows = await db.LoyaltyTransactions.AsNoTracking()
            .CountAsync(t => t.CustomerId == customerId);

        Assert.Equal(0, ledgerRows);
    }

    [Fact]
    public async Task Reconcile_AsManager_Returns403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync("/api/crm/customers/reconcile", new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> GetCardAsync(HttpClient client, int customerId) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers/{customerId}");
}
