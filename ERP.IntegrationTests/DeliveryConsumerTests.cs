using ERP.Contracts.Sales;
using ERP.Modules.Delivery.Consumers;
using ERP.Modules.Delivery.Data;
using ERP.Modules.Delivery.Entities;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Delivery.Services;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 5: the Delivery integration consumer (OrderStatusChanged
/// Shipped advance) against the shared container. The replay/no-regress
/// checks go through the shared IShipmentStatusService — the exact code path
/// the consumer runs.
/// </summary>
[Collection("integration")]
public class DeliveryConsumerTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids: Shipment.OrderId is a plain int (no FK to sales); the
    // high range never collides with real data in the shared container.
    private static int _orderCounter = 770_000_000;

    private async Task<int> SeedCreatedShipmentAsync()
    {
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);
        var orderId = Interlocked.Increment(ref _orderCounter);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        db.Shipments.Add(new Shipment
        {
            OrderId = orderId,
            ProviderId = providerId,
            Status = ShipmentStatus.Created,
        });
        await db.SaveChangesAsync();

        return orderId;
    }

    [Fact]
    public async Task OrderStatusChanged_Shipped_AdvancesCreatedShipment()
    {
        var orderId = await SeedCreatedShipmentAsync();

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddDbContext<DeliveryDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                s.AddScoped<IShipmentStatusService, ShipmentStatusService>();
            },
            x => x.AddConsumer<DeliveryOrderStatusChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            OldStatus = "Paid",
            NewStatus = "Shipped",
        });
        Assert.True(await harness.Consumed.Any<OrderStatusChangedIntegrationEvent>());

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
        var shipment = await db.Shipments.AsNoTracking().SingleAsync(s => s.OrderId == orderId);
        Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
    }

    [Fact]
    public async Task ApplyStatusChanged_NonShippedIsNoOp_ShippedAdvancesOnce()
    {
        var orderId = await SeedCreatedShipmentAsync();

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IShipmentStatusService>();

            // A non-Shipped transition never touches the shipment.
            await service.ApplyOrderStatusChangedAsync(orderId, "Paid");

            var db = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
            var shipment = await db.Shipments.AsNoTracking().SingleAsync(s => s.OrderId == orderId);
            Assert.Equal(ShipmentStatus.Created, shipment.Status);

            // Shipped advances Created → InTransit; a replay is a no-op
            // (InTransit is never touched again, no regression).
            await service.ApplyOrderStatusChangedAsync(orderId, "Shipped");
            await service.ApplyOrderStatusChangedAsync(orderId, "Shipped");
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DeliveryDbContext>();
            var shipment = await db.Shipments.AsNoTracking().SingleAsync(s => s.OrderId == orderId);
            Assert.Equal(ShipmentStatus.InTransit, shipment.Status);
        }
    }
}
