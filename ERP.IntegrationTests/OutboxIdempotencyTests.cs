using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Sales;
using ERP.Core.Data;
using ERP.Modules.Analytics.Data;
using ERP.Modules.CRM.Data;
using ERP.Modules.Finance.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 23, Step 4: the outbox is at-least-once, so a row that was delivered can
/// be delivered again (a crash after the handler ran but before
/// <c>ProcessedAt</c> was written). These tests reset a processed row and run
/// the processor again, then assert that every outbox consumer stayed
/// idempotent: one invoice with its lines (Finance), one CRM order and one
/// loyalty ledger entry per kind (CRM), and one row per source key (Analytics).
/// Stage 30 Крок 6: the replayed rows are contract-shaped (decision D1), so
/// the replay also exercises the bridge → legacy-handler delivery path.
/// </summary>
[Collection("integration")]
public class OutboxIdempotencyTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task RedeliveredOrderCommitted_DoesNotDuplicateFinanceCrmOrReadModels()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(
            client, $"WH-idem-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(
            client, $"Товар {tag}", basePrice: 150m);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 10);
        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");

        var orderId = await ReadModelTestSupport.CreateOrderAsync(
            client, warehouseId, customerId, itemId, quantity: 2);

        var before = await SnapshotAsync(orderId, customerId, warehouseId, itemId);
        Assert.Equal(1, before.Invoices);
        Assert.Equal(1, before.InvoiceItems);
        Assert.Equal(1, before.CrmOrders);
        Assert.Equal(1, before.OrderReadModels);

        try
        {
            Assert.True(await ReplayAsync(typeof(OrderCommittedIntegrationEvent), orderId));

            var after = await SnapshotAsync(orderId, customerId, warehouseId, itemId);
            Assert.Equal(before, after);
        }
        finally
        {
            await CleanupAsync(orderId, itemId);
        }
    }

    [Fact]
    public async Task RedeliveredCancellation_DoesNotDoubleReverseLoyalty()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(
            client, $"WH-idem-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(
            client, $"Товар {tag}", basePrice: 500m);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 10);
        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");
        await _fixture.SeedLoyaltyAsync(customerId, pointsBalance: 200);

        var create = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 50,
            items = new[] { new { itemId, quantity = 1 } },
        });
        create.EnsureSuccessStatusCode();
        var orderId = (await create.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        var cancel = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status",
            new { status = (int)OrderStatus.Cancelled });
        cancel.EnsureSuccessStatusCode();

        var before = await SnapshotAsync(orderId, customerId, warehouseId, itemId);
        // Redeem on commit + RestoreRedeem on cancel, and the balance is whole again.
        Assert.True(before.LoyaltyEntries >= 2);
        Assert.Equal(200, before.LoyaltyPoints);
        Assert.Equal(1, before.CrmOrders);

        try
        {
            Assert.True(await ReplayAsync(typeof(OrderCancelledIntegrationEvent), orderId));
            Assert.True(await ReplayAsync(typeof(OrderStatusChangedIntegrationEvent), orderId));

            var after = await SnapshotAsync(orderId, customerId, warehouseId, itemId);
            Assert.Equal(before, after);
        }
        finally
        {
            await CleanupAsync(orderId, itemId);
        }
    }

    private async Task<DeliverySnapshot> SnapshotAsync(
        int orderId, int customerId, int warehouseId, int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var finance = services.GetRequiredService<FinanceDbContext>();
        var crm = services.GetRequiredService<CrmDbContext>();
        var analytics = services.GetRequiredService<AnalyticsDbContext>();

        var invoiceIds = await finance.Invoices
            .AsNoTracking()
            .Where(i => i.OrderId == orderId)
            .Select(i => i.Id)
            .ToListAsync();

        return new DeliverySnapshot(
            invoiceIds.Count,
            await finance.InvoiceItems
                .AsNoTracking()
                .CountAsync(ii => invoiceIds.Contains(ii.InvoiceId)),
            await crm.CustomerOrders
                .AsNoTracking()
                .CountAsync(o => o.OrderId == orderId),
            await crm.LoyaltyTransactions
                .AsNoTracking()
                .CountAsync(t => t.OrderId == orderId),
            await crm.LoyaltyAccounts
                .AsNoTracking()
                .Where(a => a.CustomerId == customerId)
                .Select(a => a.PointsBalance)
                .SingleOrDefaultAsync(),
            await analytics.OrderReadModels
                .AsNoTracking()
                .CountAsync(o => o.OrderId == orderId),
            await analytics.StockLevelReadModels
                .AsNoTracking()
                .CountAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId),
            await analytics.StockMovementReadModels
                .AsNoTracking()
                .CountAsync(m => m.ItemId == itemId));
    }

    /// <summary>
    /// Simulates a duplicate delivery: the payload stays the same, only
    /// <c>ProcessedAt</c> is cleared, so the processor picks the row up again.
    /// </summary>
    private async Task<bool> ReplayAsync(Type eventType, int orderId)
    {
        var fragment = $"\"orderId\":{orderId},";
        Guid[] ids;

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
            ids = await db.OutboxMessages
                .Where(m => m.Type == eventType.FullName && m.Payload.Contains(fragment))
                .Select(m => m.Id)
                .ToArrayAsync();

            if (ids.Length == 0)
            {
                return false;
            }

            await db.OutboxMessages
                .Where(m => ids.Contains(m.Id))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(m => m.ProcessedAt, (DateTime?)null));
        }

        await _fixture.DrainOutboxAsync();
        return true;
    }

    private async Task CleanupAsync(int orderId, int itemId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        await db.OutboxMessages
            .Where(m => m.Payload.Contains($"\"orderId\":{orderId},")
                || m.Payload.Contains($"\"itemId\":{itemId},"))
            .ExecuteDeleteAsync();
    }

    private sealed record DeliverySnapshot(
        int Invoices,
        int InvoiceItems,
        int CrmOrders,
        int LoyaltyEntries,
        int LoyaltyPoints,
        int OrderReadModels,
        int StockLevelReadModels,
        int StockMovements);
}
