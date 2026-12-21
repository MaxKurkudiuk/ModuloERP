using ERP.Contracts.Sales;
using ERP.Modules.CRM.Consumers;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using ERP.Modules.CRM.Options;
using ERP.Modules.CRM.Services;
using ERP.Modules.Sales.Entities;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 5: the CRM integration consumers (OrderCommitted projection,
/// OrderStatusChanged loyalty/revenue application) against the shared
/// container. Idempotency replays go through the shared IOrderEventService —
/// the exact code path the consumer runs — so the (OrderId, Type) ledger
/// checks stay deterministic.
/// </summary>
[Collection("integration")]
public class CrmConsumerTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids: CustomerOrder.OrderId is a plain int (no FK to sales);
    // the high range never collides with real data in the shared container.
    private static int _orderCounter = 760_000_000;

    private void RegisterCrmServices(IServiceCollection s)
    {
        s.AddDbContext<CrmDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
        s.AddOptions<CrmOptions>();
        s.AddScoped<ICustomerOrderProjection, CustomerOrderProjection>();
        s.AddScoped<ILoyaltyService, LoyaltyService>();
        s.AddScoped<ICustomerMetricsService, CustomerMetricsService>();
        s.AddScoped<IOrderEventService, OrderEventService>();
    }

    [Fact]
    public async Task OrderCommitted_ConsumerProjectsOrder_AndReservesPoints()
    {
        var customerId = await _fixture.CreateCustomerAsync();
        await _fixture.SeedLoyaltyAsync(customerId, pointsBalance: 100);
        var orderId = Interlocked.Increment(ref _orderCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterCrmServices,
            x => x.AddConsumer<CrmOrderCommittedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderCommittedIntegrationEvent
        {
            OrderId = orderId,
            CustomerId = customerId,
            TotalAmount = 500m,
            PointsRedeemed = 10,
        });
        Assert.True(await harness.Consumed.Any<OrderCommittedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

            var order = await db.CustomerOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(OrderStatus.Pending, order.Status);
            Assert.Equal(500m, order.TotalAmount);
            Assert.Equal(10, order.PointsRedeemed);

            // Ledger: one Redeem entry keyed (OrderId, Type).
            var redeem = await db.LoyaltyTransactions.AsNoTracking()
                .SingleAsync(t => t.OrderId == orderId && t.Type == LoyaltyTransactionType.Redeem);
            Assert.Equal(10, redeem.Points);
        }
    }

    [Fact]
    public async Task OrderCommitted_LegacyOrder_IsSkipped()
    {
        var orderId = Interlocked.Increment(ref _orderCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterCrmServices,
            x => x.AddConsumer<CrmOrderCommittedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderCommittedIntegrationEvent
        {
            OrderId = orderId,
            CustomerId = null, // legacy order: nothing to project
            TotalAmount = 500m,
        });
        Assert.True(await harness.Consumed.Any<OrderCommittedIntegrationEvent>());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();
        var count = await db.CustomerOrders.AsNoTracking().CountAsync(o => o.OrderId == orderId);
        Assert.Equal(0, count);
    }

    [Fact]
    public async Task OrderStatusChanged_Paid_EarnsOnce_ReplayIsNoOp()
    {
        var customerId = await _fixture.CreateCustomerAsync();
        await _fixture.SeedLoyaltyAsync(customerId, pointsBalance: 0);
        var orderId = Interlocked.Increment(ref _orderCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            RegisterCrmServices,
            x => x.AddConsumer<CrmOrderStatusChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        // Out-of-order event (no committed event first): EnsureAsync creates
        // the Pending row, the transition then moves it to Paid.
        await harness.Bus.Publish(new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            CustomerId = customerId,
            OldStatus = "Pending",
            NewStatus = "Paid",
            TotalAmount = 300m,
        });
        Assert.True(await harness.Consumed.Any<OrderStatusChangedIntegrationEvent>());

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

            var order = await db.CustomerOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(OrderStatus.Paid, order.Status);
            Assert.NotNull(order.RevenueAt);
            Assert.True(order.PointsEarned > 0);
        }

        // Replay through the shared service: the ledger key (OrderId, Type)
        // makes the second application a no-op.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IOrderEventService>();
            await service.ApplyStatusChangedAsync(
                orderId, customerId, "Paid", totalAmount: 300m, pointsRedeemed: 0,
                occurredAt: DateTime.UtcNow);
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CrmDbContext>();

            var earnCount = await db.LoyaltyTransactions.AsNoTracking()
                .CountAsync(t => t.OrderId == orderId && t.Type == LoyaltyTransactionType.Earn);
            Assert.Equal(1, earnCount);

            var order = await db.CustomerOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(OrderStatus.Paid, order.Status);
        }
    }
}
