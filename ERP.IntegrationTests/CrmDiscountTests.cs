using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.4: discount resolution and the read-only quote preview.
// Rules are seeded through the DbContext and always scoped to Platinum so they
// cannot leak into other test classes (which use Bronze customers), because the
// shared container runs every class against the same database.
[Collection("integration")]
public class CrmDiscountTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task Quote_BronzeCustomerWithoutRules_HasNoDiscount()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Бронза {Guid.NewGuid():N}");

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(0m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(0m, quote.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(1000m, quote.GetProperty("totalAmount").GetDecimal());
        Assert.Equal(0, quote.GetProperty("maxRedeemablePoints").GetInt32());
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("discountRuleId").ValueKind);
        Assert.Equal("Бронза", quote.GetProperty("loyaltyTierName").GetString());
    }

    [Fact]
    public async Task Quote_SilverCustomer_GetsBaseTierDiscount()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Срібло {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Silver);

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(3m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(30m, quote.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(970m, quote.GetProperty("totalAmount").GetDecimal());
        Assert.Equal("Silver", quote.GetProperty("loyaltyTier").GetString());
        Assert.Equal("Срібло", quote.GetProperty("loyaltyTierName").GetString());
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("discountRuleId").ValueKind);
    }

    [Fact]
    public async Task Quote_PercentRuleBeatsBaseDiscount_AndIsSnapshotted()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync();
        var ruleId = await CreateRuleAsync(r =>
        {
            r.Name = "Платинова акція";
            r.Type = DiscountType.Percent;
            r.Value = 10m;
            r.AppliesToTier = LoyaltyTier.Platinum;
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(ruleId, quote.GetProperty("discountRuleId").GetInt32());
        Assert.Equal("Платинова акція", quote.GetProperty("discountRuleName").GetString());
        Assert.Equal(10m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(100m, quote.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(900m, quote.GetProperty("totalAmount").GetDecimal());
    }

    [Fact]
    public async Task Quote_FixedRule_IsConvertedToPercent()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync();
        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Fixed;
            r.Value = 200m;
            r.AppliesToTier = LoyaltyTier.Platinum;
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(200m, quote.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(20m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(800m, quote.GetProperty("totalAmount").GetDecimal());
    }

    [Fact]
    public async Task Quote_RuleBelowTierBase_IsIgnored()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Срібло {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Silver);

        // A 2 % rule loses to Silver's 3 % base discount.
        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Percent;
            r.Value = 2m;
            r.AppliesToTier = LoyaltyTier.Silver;
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(3m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(30m, quote.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("discountRuleId").ValueKind);
    }

    [Fact]
    public async Task Quote_RuleTiedWithTierBase_Wins()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Срібло {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Silver);
        var ruleId = await CreateRuleAsync(r =>
        {
            r.Name = "Срібна акція";
            r.Type = DiscountType.Percent;
            r.Value = 3m;
            r.AppliesToTier = LoyaltyTier.Silver;
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(ruleId, quote.GetProperty("discountRuleId").GetInt32());
        Assert.Equal(30m, quote.GetProperty("discountAmount").GetDecimal());
    }

    [Fact]
    public async Task Quote_RulesOutsideTheirWindowOrThreshold_AreIgnored()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync();

        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Percent;
            r.Value = 10m;
            r.AppliesToTier = LoyaltyTier.Platinum;
            r.MinOrderAmount = 2000m;
        });
        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Percent;
            r.Value = 10m;
            r.AppliesToTier = LoyaltyTier.Platinum;
            r.ValidTo = DateTime.UtcNow.AddDays(-1);
        });
        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Percent;
            r.Value = 10m;
            r.AppliesToTier = LoyaltyTier.Platinum;
            r.ValidFrom = DateTime.UtcNow.AddDays(1);
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        // Platinum's own 7 % base remains.
        Assert.Equal(7m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(70m, quote.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("discountRuleId").ValueKind);
    }

    [Fact]
    public async Task Quote_RulesForOtherTierOrSegment_AreIgnored()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync();

        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Percent;
            r.Value = 10m;
            r.AppliesToTier = LoyaltyTier.Gold;
        });
        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Percent;
            r.Value = 10m;
            r.AppliesToTier = LoyaltyTier.Platinum;
            r.AppliesToSegment = RfmSegment.Champions;
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(7m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(JsonValueKind.Null, quote.GetProperty("discountRuleId").ValueKind);
    }

    [Fact]
    public async Task Quote_EqualAmountRules_PreferHigherPriorityThenNewer()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync();

        var lowPriorityId = await CreateRuleAsync(r =>
        {
            r.Name = "Низький пріоритет";
            r.Type = DiscountType.Fixed;
            r.Value = 300m;
            r.AppliesToTier = LoyaltyTier.Platinum;
            r.Priority = 1;
        });
        var highPriorityId = await CreateRuleAsync(r =>
        {
            r.Name = "Високий пріоритет";
            r.Type = DiscountType.Fixed;
            r.Value = 300m;
            r.AppliesToTier = LoyaltyTier.Platinum;
            r.Priority = 5;
        });
        var samePriorityNewerId = await CreateRuleAsync(r =>
        {
            r.Name = "Новіший";
            r.Type = DiscountType.Fixed;
            r.Value = 300m;
            r.AppliesToTier = LoyaltyTier.Platinum;
            r.Priority = 5;
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(samePriorityNewerId, quote.GetProperty("discountRuleId").GetInt32());
        Assert.True(samePriorityNewerId > highPriorityId && highPriorityId > lowPriorityId);
    }

    [Fact]
    public async Task Quote_RuleAmount_IsCappedAtSubtotal()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync();
        await CreateRuleAsync(r =>
        {
            r.Type = DiscountType.Fixed;
            r.Value = 5000m;
            r.AppliesToTier = LoyaltyTier.Platinum;
        });

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 0);

        Assert.Equal(1000m, quote.GetProperty("discountAmount").GetDecimal());
        Assert.Equal(100m, quote.GetProperty("discountPercent").GetDecimal());
        Assert.Equal(0m, quote.GetProperty("totalAmount").GetDecimal());
    }

    [Fact]
    public async Task Quote_RedeemPoints_CappedByPercentAndBalance()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync(pointsBalance: 500);

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 500);

        // 20 % of 1 000 = 200 points, even though the balance is 500.
        Assert.Equal(200, quote.GetProperty("maxRedeemablePoints").GetInt32());
        Assert.Equal(200, quote.GetProperty("pointsRedeemed").GetInt32());
        Assert.Equal(200m, quote.GetProperty("pointsDiscountAmount").GetDecimal());
        Assert.Equal(730m, quote.GetProperty("totalAmount").GetDecimal()); // 1000 - 70 - 200
    }

    [Fact]
    public async Task Quote_RedeemPoints_CappedByBalance()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync(pointsBalance: 50);

        var quote = await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 500);

        Assert.Equal(50, quote.GetProperty("maxRedeemablePoints").GetInt32());
        Assert.Equal(50, quote.GetProperty("pointsRedeemed").GetInt32());
        Assert.Equal(880m, quote.GetProperty("totalAmount").GetDecimal()); // 1000 - 70 - 50
    }

    [Fact]
    public async Task Quote_DoesNotWriteBalanceOrLedger()
    {
        var client = await ManagerClientAsync();
        var customerId = await CreatePlatinumCustomerAsync(pointsBalance: 500);

        await QuoteAsync(client, customerId, subtotal: 1000m, redeemPoints: 200);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var account = await db.LoyaltyAccounts.AsNoTracking()
            .SingleAsync(a => a.CustomerId == customerId);
        var ledgerCount = await db.LoyaltyTransactions.AsNoTracking()
            .CountAsync(t => t.CustomerId == customerId);

        Assert.Equal(500, account.PointsBalance);
        Assert.Equal(0, ledgerCount);
    }

    [Fact]
    public async Task Quote_InactiveOrBlockedCustomer_Returns400()
    {
        var client = await ManagerClientAsync();

        var inactiveId = await _fixture.CreateCustomerAsync(
            $"Неактивний {Guid.NewGuid():N}", CustomerStatus.Inactive);
        var blockedId = await _fixture.CreateCustomerAsync(
            $"Заблокований {Guid.NewGuid():N}", CustomerStatus.Blocked);

        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/crm/customers/{inactiveId}/quote",
                new { subtotal = 1000m, redeemPoints = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/crm/customers/{blockedId}/quote",
                new { subtotal = 1000m, redeemPoints = 0 })).StatusCode);
    }

    [Fact]
    public async Task Quote_UnknownCustomer_Returns404_AndNegativeSubtotal_Returns400()
    {
        var client = await ManagerClientAsync();

        Assert.Equal(HttpStatusCode.NotFound,
            (await client.PostAsJsonAsync("/api/crm/customers/999999/quote",
                new { subtotal = 1000m, redeemPoints = 0 })).StatusCode);

        var customerId = await _fixture.CreateCustomerAsync();
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/quote",
                new { subtotal = -1m, redeemPoints = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync($"/api/crm/customers/{customerId}/quote",
                new { subtotal = 100m, redeemPoints = -5 })).StatusCode);
    }

    private async Task<HttpClient> ManagerClientAsync()
    {
        // The shared container means rules from an earlier test in this class
        // would still be active; start every test from an empty rule table.
        await ResetRulesAsync();

        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task ResetRulesAsync()
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        await db.DiscountRules.ExecuteDeleteAsync();
    }

    private async Task<int> CreatePlatinumCustomerAsync(int pointsBalance = 0)
    {
        var customerId = await _fixture.CreateCustomerAsync($"Платина {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Platinum, pointsBalance);
        return customerId;
    }

    private static async Task<JsonElement> QuoteAsync(
        HttpClient client, int customerId, decimal subtotal, int redeemPoints)
    {
        var response = await client.PostAsJsonAsync(
            $"/api/crm/customers/{customerId}/quote",
            new { subtotal, redeemPoints });

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<int> CreateRuleAsync(Action<DiscountRule> configure)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var rule = new DiscountRule
        {
            Name = $"Правило {Guid.NewGuid():N}",
            Type = DiscountType.Percent,
            Value = 10m,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        configure(rule);
        db.DiscountRules.Add(rule);
        await db.SaveChangesAsync();

        return rule.Id;
    }
}
