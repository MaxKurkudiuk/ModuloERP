using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Events;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.Finance.Services;
using ERP.Modules.Sales.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Stage 21.5: order-driven loyalty and metrics through real Sales events.
// The order is created over HTTP (so the post-commit handlers really run), then
// its status is moved through PATCH /api/orders/{id}/status. Direct projection /
// seeding helpers live in TestFixture; manual adjustments stay in CrmLoyaltyTests.
[Collection("integration")]
public class CrmOrderLoyaltyTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task PendingOrder_ReservesPoints_And_ShowsAsPipeline()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Бали {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Bronze, pointsBalance: 500);

        var (itemId, warehouseId) = await SeedStockAsync(price: 300m);
        var order = await CreateOrderAsync(
            client, warehouseId, customerId, itemId, quantity: 1, redeemPoints: 100);
        var orderId = order.GetProperty("id").GetInt32();

        // 20 % of 300 = 60, so the requested 100 is clamped by the quote.
        Assert.Equal(60, order.GetProperty("pointsRedeemed").GetInt32());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var projection = await db.CustomerOrders.AsNoTracking()
            .SingleAsync(o => o.OrderId == orderId);
        Assert.Equal(CustomerOrderStatus.Pending, projection.Status);
        // TotalAmount is the payable total: 300 − 60 points (1 UAH per point).
        Assert.Equal(240m, projection.TotalAmount);
        Assert.Equal(60, projection.PointsRedeemed);

        var account = await db.LoyaltyAccounts.AsNoTracking()
            .SingleAsync(a => a.CustomerId == customerId);
        Assert.Equal(440, account.PointsBalance);
        Assert.Equal(60, account.TotalRedeemed);

        var redeem = await db.LoyaltyTransactions.AsNoTracking()
            .SingleAsync(t => t.OrderId == orderId && t.Type == LoyaltyTransactionType.Redeem);
        Assert.Equal(60, redeem.Points);

        var card = await GetCardAsync(client, customerId);
        Assert.Equal(240m, card.GetProperty("pipelineAmount").GetDecimal());
        Assert.Equal(0, card.GetProperty("ordersCount").GetInt32());
        Assert.Equal(0m, card.GetProperty("totalSpent").GetDecimal());
    }

    [Fact]
    public async Task PaidOrder_EarnsOnce_AndShippedDoesNotDouble()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Оплата {Guid.NewGuid():N}");
        var (itemId, warehouseId) = await SeedStockAsync(price: 350m);

        var order = await CreateOrderAsync(client, warehouseId, customerId, itemId, quantity: 1);
        var orderId = order.GetProperty("id").GetInt32();

        await SetStatusAsync(client, orderId, OrderStatus.Paid);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var account = await db.LoyaltyAccounts.AsNoTracking()
                .SingleAsync(a => a.CustomerId == customerId);

            // floor(350 / 100) × 1 point = 3.
            Assert.Equal(3, account.PointsBalance);
            Assert.Equal(3, account.TotalEarned);

            var earned = await db.LoyaltyTransactions.AsNoTracking()
                .SingleAsync(t => t.OrderId == orderId && t.Type == LoyaltyTransactionType.Earn);
            Assert.Equal(3, earned.Points);

            var projection = await db.CustomerOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(CustomerOrderStatus.Paid, projection.Status);
            Assert.NotNull(projection.RevenueAt);
            Assert.Equal(3, projection.PointsEarned);
        }

        await SetStatusAsync(client, orderId, OrderStatus.Shipped);

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var account = await db.LoyaltyAccounts.AsNoTracking()
                .SingleAsync(a => a.CustomerId == customerId);
            var earnCount = await db.LoyaltyTransactions.AsNoTracking()
                .CountAsync(t => t.OrderId == orderId && t.Type == LoyaltyTransactionType.Earn);

            Assert.Equal(3, account.PointsBalance);
            Assert.Equal(1, earnCount);

            var projection = await db.CustomerOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(CustomerOrderStatus.Shipped, projection.Status);
        }

        var card = await GetCardAsync(client, customerId);
        Assert.Equal(1, card.GetProperty("ordersCount").GetInt32());
        Assert.Equal(350m, card.GetProperty("totalSpent").GetDecimal());
    }

    [Fact]
    public async Task CancelPending_RestoresReservedPoints()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Скасування {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Bronze, pointsBalance: 200);

        var (itemId, warehouseId) = await SeedStockAsync(price: 500m);
        var order = await CreateOrderAsync(
            client, warehouseId, customerId, itemId, quantity: 1, redeemPoints: 50);
        var orderId = order.GetProperty("id").GetInt32();

        await SetStatusAsync(client, orderId, OrderStatus.Cancelled);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var account = await db.LoyaltyAccounts.AsNoTracking()
            .SingleAsync(a => a.CustomerId == customerId);
        Assert.Equal(200, account.PointsBalance);
        Assert.Equal(0, account.TotalRedeemed);

        var restored = await db.LoyaltyTransactions.AsNoTracking()
            .SingleAsync(t => t.OrderId == orderId
                && t.Type == LoyaltyTransactionType.RestoreRedeem);
        Assert.Equal(50, restored.Points);

        var projection = await db.CustomerOrders.AsNoTracking()
            .SingleAsync(o => o.OrderId == orderId);
        Assert.Equal(CustomerOrderStatus.Cancelled, projection.Status);
        Assert.NotNull(projection.CancelledAt);

        var card = await GetCardAsync(client, customerId);
        Assert.Equal(0m, card.GetProperty("pipelineAmount").GetDecimal());
    }

    [Fact]
    public async Task CancelPaid_RestoresRedeemed_AndReversesEarned()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Повернення {Guid.NewGuid():N}");
        await _fixture.SeedLoyaltyAsync(customerId, LoyaltyTier.Bronze, pointsBalance: 200);

        var (itemId, warehouseId) = await SeedStockAsync(price: 300m);
        var order = await CreateOrderAsync(
            client, warehouseId, customerId, itemId, quantity: 1, redeemPoints: 50);
        var orderId = order.GetProperty("id").GetInt32();

        await SetStatusAsync(client, orderId, OrderStatus.Paid);
        await SetStatusAsync(client, orderId, OrderStatus.Cancelled);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var account = await db.LoyaltyAccounts.AsNoTracking()
            .SingleAsync(a => a.CustomerId == customerId);
        Assert.Equal(200, account.PointsBalance);
        Assert.Equal(0, account.TotalEarned);
        Assert.Equal(0, account.TotalRedeemed);

        var types = await db.LoyaltyTransactions.AsNoTracking()
            .Where(t => t.OrderId == orderId)
            .Select(t => t.Type)
            .ToListAsync();

        Assert.Contains(LoyaltyTransactionType.Earn, types);
        Assert.Contains(LoyaltyTransactionType.Redeem, types);
        Assert.Contains(LoyaltyTransactionType.ReverseEarn, types);
        Assert.Contains(LoyaltyTransactionType.RestoreRedeem, types);

        var card = await GetCardAsync(client, customerId);
        Assert.Equal(0, card.GetProperty("ordersCount").GetInt32());
        Assert.Equal(0m, card.GetProperty("totalSpent").GetDecimal());
        Assert.Equal(0, card.GetProperty("loyalty").GetProperty("tier").GetInt32());
    }

    [Fact]
    public async Task RepeatedCommittedEvent_IsIdempotent()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Повтор {Guid.NewGuid():N}");
        var (itemId, warehouseId) = await SeedStockAsync(price: 250m);

        var order = await CreateOrderAsync(client, warehouseId, customerId, itemId, quantity: 1);
        var orderId = order.GetProperty("id").GetInt32();

        await using (var scope = _fixture.Factory.Services.CreateAsyncScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
            await publisher.Publish(new OrderCommittedEvent
            {
                OrderId = orderId,
                CustomerId = customerId,
                CustomerName = "Повтор",
                CustomerPhone = "+380000000000",
                TotalAmount = 250m,
                PointsRedeemed = 0,
                CreatedAt = DateTime.UtcNow,
            });
        }

        using var assertScope = _fixture.Factory.Services.CreateScope();
        var db = assertScope.ServiceProvider.GetRequiredService<CrmDbContext>();

        var projections = await db.CustomerOrders.AsNoTracking()
            .CountAsync(o => o.OrderId == orderId);
        var ledger = await db.LoyaltyTransactions.AsNoTracking()
            .CountAsync(t => t.OrderId == orderId);

        Assert.Equal(1, projections);
        Assert.Equal(0, ledger);
    }

    [Fact]
    public async Task PaidOrder_UpgradesTierFromLtv()
    {
        var client = await ManagerClientAsync();
        var customerId = await _fixture.CreateCustomerAsync($"Рівень {Guid.NewGuid():N}");
        var (itemId, warehouseId) = await SeedStockAsync(price: 12_000m);

        var order = await CreateOrderAsync(client, warehouseId, customerId, itemId, quantity: 1);
        await SetStatusAsync(client, order.GetProperty("id").GetInt32(), OrderStatus.Paid);

        var card = await GetCardAsync(client, customerId);

        Assert.Equal(12_000m, card.GetProperty("totalSpent").GetDecimal());
        // 12 000 crosses the Silver threshold (10 000).
        Assert.Equal(1, card.GetProperty("loyalty").GetProperty("tier").GetInt32());
    }

    [Fact]
    public async Task StatusEventWithoutCommittedEvent_CreatesProjection_AndEarns()
    {
        var customerId = await _fixture.CreateCustomerAsync($"Пізно {Guid.NewGuid():N}");
        var orderId = await _fixture.SeedSalesOrderAsync(
            customerId, 500m, OrderStatus.Paid, DateTime.UtcNow.AddMinutes(-1));

        // Stage 31 Крок 2 (ADR 0003): the fiscal handler reads Finance's own
        // committed-order projection. The seeded order has no event trail, so
        // the projection row the OrderCommitted event would have produced is
        // seeded here too — CRM still never saw the committed event.
        using (var seedScope = _fixture.Factory.Services.CreateAsyncScope())
        {
            var projectionService = seedScope.ServiceProvider
                .GetRequiredService<ICommittedOrderProjectionService>();
            await projectionService.RecordAsync(new CommittedOrderProjectionData
            {
                OrderId = orderId,
                CustomerName = "Тестовий клієнт",
                CustomerInfo = """{"name":"Тест","phone":"+380000000000"}""",
                Subtotal = 500m,
                TotalAmount = 500m,
                CommittedAt = DateTime.UtcNow.AddMinutes(-1),
            });
        }

        // Simulate the out-of-order case: CRM never saw OrderCommittedEvent.
        var client = await ManagerClientAsync();
        await using (var scope = _fixture.Factory.Services.CreateAsyncScope())
        {
            var publisher = scope.ServiceProvider.GetRequiredService<IPublisher>();
            await publisher.Publish(new OrderStatusChangedCommittedEvent
            {
                OrderId = orderId,
                CustomerId = customerId,
                OldStatus = nameof(OrderStatus.Pending),
                NewStatus = nameof(OrderStatus.Paid),
                TotalAmount = 500m,
                PointsRedeemed = 0,
                ChangedAt = DateTime.UtcNow,
            });
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
            var projection = await db.CustomerOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(CustomerOrderStatus.Paid, projection.Status);
            Assert.NotNull(projection.RevenueAt);

            var earned = await db.LoyaltyTransactions.AsNoTracking()
                .SingleAsync(t => t.OrderId == orderId && t.Type == LoyaltyTransactionType.Earn);
            Assert.Equal(5, earned.Points);
        }

        var card = await GetCardAsync(client, customerId);
        Assert.Equal(500m, card.GetProperty("totalSpent").GetDecimal());
        Assert.Equal(1, card.GetProperty("ordersCount").GetInt32());
    }

    private async Task<HttpClient> ManagerClientAsync()
    {
        var client = _fixture.Client;
        var token = await _fixture.LoginAsManagerAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task SetStatusAsync(HttpClient client, int orderId, OrderStatus status)
    {
        var response = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = (int)status });
        response.EnsureSuccessStatusCode();
    }

    private static async Task<JsonElement> CreateOrderAsync(
        HttpClient client, int warehouseId, int customerId, int itemId,
        int quantity, int redeemPoints = 0)
    {
        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints,
            items = new[] { new { itemId, quantity } },
        });

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> GetCardAsync(HttpClient client, int customerId) =>
        await client.GetFromJsonAsync<JsonElement>($"/api/crm/customers/{customerId}");

    private async Task<(int ItemId, int WarehouseId)> SeedStockAsync(
        decimal price, int quantity = 30)
    {
        var client = _fixture.Client;

        int itemId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var core = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            var item = new CoreItem
            {
                Code = $"CRM-{Guid.NewGuid():N}",
                Name = "CRM loyalty test item",
                Type = "Product",
                BasePrice = price,
            };
            core.Items.Add(item);
            await core.SaveChangesAsync();
            itemId = item.Id;
        }

        var warehouse = await client.PostAsJsonAsync(
            "/api/warehouses", new { name = $"CRM WH {Guid.NewGuid():N}", location = "Test" });
        warehouse.EnsureSuccessStatusCode();
        var warehouseId = (await warehouse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var stock = await client.PostAsJsonAsync(
            "/api/stocks/adjust", new { warehouseId, itemId, quantity });
        stock.EnsureSuccessStatusCode();

        return (itemId, warehouseId);
    }
}
