using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.4: discount rule CRUD, role matrix, validation and the tier catalog.
// Rules are always scoped to a non-Bronze tier so they cannot leak into the
// order tests, which use Bronze customers; the table is cleared per test.
[Collection("integration")]
public class CrmDiscountRuleTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateRule_AsAdmin_ReturnsCreated_AndListed()
    {
        var client = await AdminClientAsync();

        var response = await client.PostAsJsonAsync("/api/crm/discount-rules", new
        {
            name = "Золота акція",
            type = DiscountType.Percent,
            value = 8m,
            appliesToTier = LoyaltyTier.Gold,
            minOrderAmount = 500m,
            priority = 3,
            isActive = true,
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.Content.ReadFromJsonAsync<JsonElement>();
        var id = created.GetProperty("id").GetInt32();

        Assert.Equal("Золота акція", created.GetProperty("name").GetString());
        Assert.Equal(8m, created.GetProperty("value").GetDecimal());
        Assert.Equal(2, created.GetProperty("appliesToTier").GetInt32()); // Gold
        Assert.Equal(3, created.GetProperty("priority").GetInt32());

        var list = await client.GetFromJsonAsync<JsonElement>("/api/crm/discount-rules");
        Assert.Contains(list.EnumerateArray(), r => r.GetProperty("id").GetInt32() == id);
    }

    [Fact]
    public async Task UpdateRule_AsAdmin_ChangesFields()
    {
        var client = await AdminClientAsync();
        var id = await CreateRuleAsync(client);

        var response = await client.PutAsJsonAsync($"/api/crm/discount-rules/{id}", new
        {
            name = "Оновлена акція",
            type = DiscountType.Fixed,
            value = 250m,
            appliesToTier = LoyaltyTier.Platinum,
            priority = 7,
            isActive = false,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("Оновлена акція", body.GetProperty("name").GetString());
        Assert.Equal(250m, body.GetProperty("value").GetDecimal());
        Assert.Equal(7, body.GetProperty("priority").GetInt32());
        Assert.False(body.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task DeactivateRule_StopsApplyingToQuotes()
    {
        var client = await AdminClientAsync();
        var id = await CreateRuleAsync(client, LoyaltyTier.Platinum, value: 10m);

        var customerId = await _fixture.CreateCustomerAsync($"Платина {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Platinum);

        var before = await QuoteAsync(client, customerId);
        Assert.Equal(id, before.GetProperty("discountRuleId").GetInt32());
        Assert.Equal(100m, before.GetProperty("discountAmount").GetDecimal());

        var delete = await client.DeleteAsync($"/api/crm/discount-rules/{id}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var after = await QuoteAsync(client, customerId);
        Assert.Equal(JsonValueKind.Null, after.GetProperty("discountRuleId").ValueKind);
        Assert.Equal(70m, after.GetProperty("discountAmount").GetDecimal()); // 7 % base
    }

    [Fact]
    public async Task CreateRule_AsManager_Returns403()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await client.PostAsJsonAsync("/api/crm/discount-rules", new
        {
            name = "Спроба",
            type = DiscountType.Percent,
            value = 5m,
            priority = 0,
            isActive = true,
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetRules_ManagerReads_WorkerForbidden()
    {
        var client = _fixture.Client;

        var managerToken = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", managerToken);
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync("/api/crm/discount-rules")).StatusCode);

        var workerToken = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", workerToken);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await client.GetAsync("/api/crm/discount-rules")).StatusCode);
    }

    [Fact]
    public async Task CreateRule_Validation_Returns400()
    {
        var client = await AdminClientAsync();

        // Percent above 100.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
            "/api/crm/discount-rules", new
            {
                name = "Занадто багато",
                type = DiscountType.Percent,
                value = 150m,
                priority = 0,
                isActive = true,
            })).StatusCode);

        // Zero value.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
            "/api/crm/discount-rules", new
            {
                name = "Нуль",
                type = DiscountType.Fixed,
                value = 0m,
                priority = 0,
                isActive = true,
            })).StatusCode);

        // End before start.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
            "/api/crm/discount-rules", new
            {
                name = "Дати",
                type = DiscountType.Percent,
                value = 5m,
                validFrom = "2026-05-01T00:00:00Z",
                validTo = "2026-04-01T00:00:00Z",
                priority = 0,
                isActive = true,
            })).StatusCode);

        // Unknown tier.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(
            "/api/crm/discount-rules", new
            {
                name = "Рівень",
                type = DiscountType.Percent,
                value = 5m,
                appliesToTier = 99,
                priority = 0,
                isActive = true,
            })).StatusCode);
    }

    [Fact]
    public async Task Deactivate_UnknownRule_Returns404()
    {
        var client = await AdminClientAsync();

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.DeleteAsync("/api/crm/discount-rules/999999")).StatusCode);
    }

    [Fact]
    public async Task Tiers_Endpoint_ReturnsCatalog_ForAnyAuthenticatedUser()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsWarehouseWorkerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tiers = await client.GetFromJsonAsync<JsonElement>("/api/crm/loyalty/tiers");
        var rows = tiers.EnumerateArray().ToList();

        Assert.Equal(4, rows.Count);
        Assert.Equal(0, rows[0].GetProperty("tier").GetInt32());
        Assert.Equal("Бронза", rows[0].GetProperty("name").GetString());
        Assert.Equal(10_000m, rows[1].GetProperty("minLifetimeValue").GetDecimal());
        Assert.Equal(3m, rows[1].GetProperty("discountPercent").GetDecimal());
        Assert.Equal(150_000m, rows[3].GetProperty("minLifetimeValue").GetDecimal());
        Assert.Equal(7m, rows[3].GetProperty("discountPercent").GetDecimal());
    }

    private async Task<HttpClient> AdminClientAsync()
    {
        await ResetRulesAsync();

        var client = _fixture.Client;
        var token = await _fixture.LoginAsAdminAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task ResetRulesAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        await db.DiscountRules.ExecuteDeleteAsync();
    }

    private static async Task<int> CreateRuleAsync(
        HttpClient client,
        LoyaltyTier tier = LoyaltyTier.Platinum,
        decimal value = 10m)
    {
        var response = await client.PostAsJsonAsync("/api/crm/discount-rules", new
        {
            name = $"Правило {Guid.NewGuid():N}",
            type = DiscountType.Percent,
            value,
            appliesToTier = tier,
            priority = 0,
            isActive = true,
        });

        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> QuoteAsync(HttpClient client, int customerId)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/quote",
            new { subtotal = 1000m, redeemPoints = 0 });

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
}
