using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.CRM.Entities;

namespace ERP.IntegrationTests;

// Stage 21.5: LTV, pipeline, RFM scoring/segments and the manual recalculate
// endpoint. Projections are seeded directly so every threshold can be pinned
// without generating dozens of orders; the event path is covered by
// CrmOrderLoyaltyTests. Every customer is unique, so the shared container is safe.
[Collection("integration")]
public class CrmMetricsTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task PendingOrder_IsPipeline_NotLtv()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Пайплайн {Guid.NewGuid():N}");
        await _fixture.SeedCustomerOrderAsync(customerId, 5_000m, CustomerOrderStatus.Pending);

        await RecalculateAsync(client, customerId);
        var card = await GetCardAsync(client, customerId);

        Assert.Equal(0, card.GetProperty("ordersCount").GetInt32());
        Assert.Equal(0m, card.GetProperty("totalSpent").GetDecimal());
        Assert.Equal(5_000m, card.GetProperty("pipelineAmount").GetDecimal());
        Assert.Equal("111", card.GetProperty("rfmScore").GetString());
        Assert.Equal("New", card.GetProperty("rfmSegment").GetString());
        Assert.Equal(0, card.GetProperty("loyalty").GetProperty("tier").GetInt32());
        Assert.Equal(JsonValueKind.Null, card.GetProperty("lastOrderAt").ValueKind);
    }

    [Fact]
    public async Task PaidAndShipped_CountTowardsLtv_AndDates()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Дохід {Guid.NewGuid():N}");
        var now = DateTime.UtcNow;

        await _fixture.SeedCustomerOrderAsync(
            customerId, 10_000m, CustomerOrderStatus.Paid, revenueAt: now.AddDays(-30));
        await _fixture.SeedCustomerOrderAsync(
            customerId, 5_000m, CustomerOrderStatus.Shipped, revenueAt: now.AddDays(-10));

        await RecalculateAsync(client, customerId);
        var card = await GetCardAsync(client, customerId);

        Assert.Equal(2, card.GetProperty("ordersCount").GetInt32());
        Assert.Equal(15_000m, card.GetProperty("totalSpent").GetDecimal());
        Assert.Equal(0m, card.GetProperty("pipelineAmount").GetDecimal());

        // 10 days old → R=5, 2 orders → F=2, 15 000 → M=2.
        Assert.Equal("522", card.GetProperty("rfmScore").GetString());
        Assert.Equal("Potential", card.GetProperty("rfmSegment").GetString());

        // 15 000 crosses the Silver threshold.
        Assert.Equal(1, card.GetProperty("loyalty").GetProperty("tier").GetInt32());

        var first = card.GetProperty("firstOrderAt").GetDateTime();
        var last = card.GetProperty("lastOrderAt").GetDateTime();
        Assert.True(first < last);
        Assert.Equal(now.AddDays(-30).Date, first.Date);
        Assert.Equal(now.AddDays(-10).Date, last.Date);
    }

    [Fact]
    public async Task CancelledOrder_IsIgnoredEntirely()
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Скасовано {Guid.NewGuid():N}");
        await _fixture.SeedCustomerOrderAsync(customerId, 99_999m, CustomerOrderStatus.Cancelled);

        await RecalculateAsync(client, customerId);
        var card = await GetCardAsync(client, customerId);

        Assert.Equal(0, card.GetProperty("ordersCount").GetInt32());
        Assert.Equal(0m, card.GetProperty("totalSpent").GetDecimal());
        Assert.Equal(0m, card.GetProperty("pipelineAmount").GetDecimal());
        Assert.Equal("New", card.GetProperty("rfmSegment").GetString());
        Assert.Equal(0, card.GetProperty("loyalty").GetProperty("tier").GetInt32());
    }

    [Theory]
    // (orders, amount each, days since last order, expected score, expected segment)
    [InlineData(5, 12_000, 5, "544", "Champions")]    // 60 000 → M=4, F=4, R=5
    [InlineData(3, 2_000, 5, "532", "Loyal")]         // R=5, F=3, M=2
    [InlineData(1, 2_000, 5, "511", "Potential")]    // R=5 only
    [InlineData(3, 2_000, 100, "232", "AtRisk")]     // R=2, F=3
    [InlineData(1, 2_000, 200, "111", "Lost")]       // R=1, F=1
    [InlineData(2, 1_000, 70, "321", "Regular")]     // R=3, F=2 < 3
    public async Task Rfm_Thresholds_And_Segments(
        int orders, decimal amount, int daysAgo, string expectedScore, string expectedSegment)
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"RFM {Guid.NewGuid():N}");
        var revenueAt = DateTime.UtcNow.AddDays(-daysAgo);

        for (var i = 0; i < orders; i++)
        {
            await _fixture.SeedCustomerOrderAsync(
                customerId, amount, CustomerOrderStatus.Paid, revenueAt: revenueAt);
        }

        await RecalculateAsync(client, customerId);
        var card = await GetCardAsync(client, customerId);

        Assert.Equal(expectedScore, card.GetProperty("rfmScore").GetString());
        Assert.Equal(expectedSegment, card.GetProperty("rfmSegment").GetString());
    }

    [Theory]
    [InlineData(12_000, 1)]   // Silver
    [InlineData(60_000, 2)]   // Gold
    [InlineData(160_000, 3)]  // Platinum
    public async Task Tier_FollowsLifetimeValue(decimal ltv, int expectedTier)
    {
        var client = await AdminClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Tier {Guid.NewGuid():N}");
        await _fixture.SeedCustomerOrderAsync(
            customerId, ltv, CustomerOrderStatus.Paid, revenueAt: DateTime.UtcNow.AddDays(-5));

        await RecalculateAsync(client, customerId);
        var card = await GetCardAsync(client, customerId);

        Assert.Equal(expectedTier, card.GetProperty("loyalty").GetProperty("tier").GetInt32());
    }

    [Fact]
    public async Task RecalculateAll_AsAdmin_ReturnsUpdatedCount()
    {
        var client = await AdminClientAsync();
        await _fixture.CreateCustomerAsync($"Усі {Guid.NewGuid():N}");

        var response = await client.PostAsJsonAsync("/api/crm/customers/recalculate-metrics", new { });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(body.GetProperty("customersUpdated").GetInt32() >= 1);
    }

    [Fact]
    public async Task RecalculateAll_AsManager_Returns403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync("/api/crm/customers/recalculate-metrics", new { });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Recalculate_SingleCustomer_UnknownReturns404()
    {
        var client = await AdminClientAsync();

        var response = await client.PostAsJsonAsync(
            "/api/crm/customers/999999/recalculate-metrics", new { });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task RecalculateAsync(HttpClient client, int customerId)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/recalculate-metrics", new { });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<JsonElement> GetCardAsync(HttpClient client, int customerId) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers/{customerId}");
}
