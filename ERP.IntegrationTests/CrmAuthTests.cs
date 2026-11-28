using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.CRM.Enums;

namespace ERP.IntegrationTests;

// Stage 21.10: the CRM auth matrix. The Sales order form needs customer reads
// for every role (picker, card, interactions, loyalty, live quote, tier
// catalog), so those stay behind [Authorize] only. Customer writes are
// Admin/Manager; discount rules are readable by Manager but writable by Admin;
// manual points, metrics and reconciliation are Admin-only. Every endpoint is
// 401 without a token. The shared container means each created row is isolated
// by a unique name/phone/email tag.
[Collection("integration")]
public class CrmAuthTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Anonymous_CrmEndpoints_Return401()
    {
        var client = _fixture.Client;
        client.DefaultRequestHeaders.Authorization = null;

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/crm/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/crm/customers/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/crm/customers/1/interactions")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/crm/customers/1/loyalty")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync(
                "/api/crm/customers/1/quote", new { subtotal = 100m, redeemPoints = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/crm/loyalty/tiers")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync("/api/crm/discount-rules")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/crm/customers", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/crm/customers/1/interactions", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync(
                "/api/crm/customers/1/points/adjust", new { points = 1, reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/crm/customers/recalculate-metrics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsync("/api/crm/customers/reconcile", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync(
                "/api/crm/discount-rules", new { name = "x", type = 0, value = 5m })).StatusCode);
    }

    [Fact]
    public async Task WarehouseWorker_CanReadPickerData_ButCannotWriteCrm()
    {
        var client = _fixture.Client;
        var tag = NewTag();
        var customerId = await _fixture.CreateCustomerAsync($"Клієнт доступу {tag}");

        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // The picker/order form reads this data for every authenticated role.
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/crm/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"/api/crm/customers/{customerId}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"/api/crm/customers/{customerId}/interactions")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"/api/crm/customers/{customerId}/loyalty")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/crm/loyalty/tiers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                $"/api/crm/customers/{customerId}/quote",
                new { subtotal = 100m, redeemPoints = 0 })).StatusCode);

        // Customer writes are Admin/Manager.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync(
                "/api/crm/customers", new { name = "x", phone = NewPhone() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PutAsJsonAsync(
                $"/api/crm/customers/{customerId}",
                new { name = "x", phone = NewPhone() })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PatchAsJsonAsync(
                $"/api/crm/customers/{customerId}/status",
                new { status = CustomerStatus.Inactive })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync(
                $"/api/crm/customers/{customerId}/interactions",
                new { type = InteractionType.Note, subject = "x" })).StatusCode);

        // Admin-only maintenance.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync(
                $"/api/crm/customers/{customerId}/points/adjust",
                new { points = 1, reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync(
                $"/api/crm/customers/{customerId}/recalculate-metrics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/crm/customers/recalculate-metrics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/crm/customers/reconcile", null)).StatusCode);

        // Discount rules are not part of the worker's read surface.
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/crm/discount-rules")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync(
                "/api/crm/discount-rules", new { name = "x", type = 0, value = 5m })).StatusCode);
    }

    [Fact]
    public async Task Manager_ManagesCustomers_ButNotAdminOnlyActions()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = NewTag();
        var created = await client.PostAsJsonAsync("/api/crm/customers", new
        {
            name = $"Менеджер {tag}",
            phone = NewPhone(),
            email = $"manager-{tag}@example.com",
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var customerId = (await created.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/crm/discount-rules")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync("/api/crm/discount-rules", new
            {
                name = $"Правило {tag}",
                type = DiscountType.Percent,
                value = 5m,
            })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsJsonAsync(
                $"/api/crm/customers/{customerId}/points/adjust",
                new { points = 1, reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync(
                $"/api/crm/customers/{customerId}/recalculate-metrics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/crm/customers/recalculate-metrics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.PostAsync("/api/crm/customers/reconcile", null)).StatusCode);
    }

    [Fact]
    public async Task Admin_CanManageDiscountRulesAndMaintenance()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tag = NewTag();
        var customerId = await _fixture.CreateCustomerAsync($"Адмін {tag}");
        await _fixture.SeedLoyaltyAsync(customerId, pointsBalance: 10);

        // Scoped to Platinum so the rule cannot leak into the Bronze order tests
        // that share this container; it is deactivated before the test ends.
        var rule = await client.PostAsJsonAsync("/api/crm/discount-rules", new
        {
            name = $"Правило доступу {tag}",
            type = DiscountType.Percent,
            value = 5m,
            appliesToTier = LoyaltyTier.Platinum,
            priority = 0,
            isActive = true,
        });
        Assert.Equal(HttpStatusCode.Created, rule.StatusCode);
        var ruleId = (await rule.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NoContent,
            (await client.DeleteAsync($"/api/crm/discount-rules/{ruleId}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync(
                $"/api/crm/customers/{customerId}/points/adjust",
                new { points = 5, reason = "Тест доступу" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsync(
                $"/api/crm/customers/{customerId}/recalculate-metrics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync("/api/crm/customers/recalculate-metrics", null)).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsync("/api/crm/customers/reconcile", null)).StatusCode);
    }

    private static string NewTag() => Guid.NewGuid().ToString("N")[..10];

    private static int _phoneCounter = Random.Shared.Next(700_000_000, 900_000_000);

    private static string NewPhone() =>
        "+380" + (Interlocked.Increment(ref _phoneCounter) % 1_000_000_000).ToString("D9");
}
