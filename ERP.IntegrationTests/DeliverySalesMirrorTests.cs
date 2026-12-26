using ERP.Contracts.Core;
using ERP.Contracts.Delivery;
using ERP.Core.Contracts;
using ERP.Core.Data;
using ERP.Core.Messaging;
using ERP.Core.Services;
using ERP.Modules.Delivery.Enums;
using ERP.Modules.Sales.Consumers;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 31 Крок 4: the BUS half of the Delivery → Sales mirror. The shared
/// InProcess fixture exercises the MediatR handler counterparts through the
/// journal drain (DeliveryShipmentTests / DeliveryTrackingTests); this class
/// pins the MassTransit consumers that run when the bus is registered (bus
/// mode, the Dual bus half, Stage 32/34):
/// <list type="bullet">
/// <item><description>ShipmentSynced applies the absolute field write keyed by
/// OrderId — a redelivery is a restatement, never a conflict; an unknown
/// DeliveryStatus string is logged and skipped; a missing order is logged and
/// acked (data, never a retry storm).</description></item>
/// <item><description>ShipmentDelivered attempts the Shipped transition behind
/// Sales' own AllowedTransitions guard: a Paid order ships (the ShippedAt stamp
/// stays on the Sales side), a non-Paid order stays put (expected, not an
/// alarm — information level), a redelivery on Shipped is a same-status
/// no-op, a missing order is logged and acked.</description></item>
/// </list>
/// Harness pattern (the Крок 2 Finance precedent): real SalesService over the
/// shared Testcontainers database, a recording publisher, stubs for the
/// dependencies the mirror path never touches; the in-memory bus needs no
/// broker. InProcess runs ONE path only (bus not registered in the fixture),
/// so there is no double application to guard against here.
/// </summary>
[Collection("integration")]
public class DeliverySalesMirrorTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids for the missing-order tests: sales."Orders" ids come from
    // the database identity; the high range never collides with real data or
    // the other suites' synthetic ranges (700M-770M taken, 900M+ fixture).
    private static int _missingOrderCounter = 780_000_000;
    private static int _shipmentIdCounter = 781_000_000;

    /// <summary>Captures the events the Sales services publish.</summary>
    private sealed class RecordingEventPublisher : IEventPublisher
    {
        public List<ERP.Contracts.Common.IntegrationEvent> Published { get; } = [];

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
            where T : ERP.Contracts.Common.IntegrationEvent
        {
            Published.Add(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>The pricing directory is never reached by the mirror path.</summary>
    private sealed class UnusableCustomerDirectory : ICustomerDirectory
    {
        public Task<OrderCustomerQuote> GetForOrderAsync(
            int customerId,
            decimal subtotal,
            int redeemPoints,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    /// <summary>
    /// Records log levels so the error-policy tests can pin the consumers'
    /// log-and-ack policy: without the catch arms, MassTransit would swallow
    /// the exception and this logger would stay silent.
    /// </summary>
    private sealed class RecordingLogger<TCategoryName> : ILogger<TCategoryName>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
            => Levels.Add(logLevel);
    }

    /// <summary>
    /// Registers the Sales module services the shipment consumers need, on the
    /// shared Testcontainers database: real SalesService over real DbContexts
    /// (including the Крок 4 catalog read contract), a recording publisher,
    /// stubs for the dependencies the mirror path never touches.
    /// </summary>
    private async Task<ServiceProvider> StartSalesHarnessAsync(
        Action<IBusRegistrationConfigurator> registerConsumers,
        Action<IServiceCollection>? extraServices = null)
    {
        return await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddDbContext<SalesDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                s.AddDbContext<CoreDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                // Stage 31 Крок 4: SalesService reads catalog data through the
                // read contract — the in-process reader over the shared DB.
                s.AddScoped<ICatalogReader, CoreCatalogReader>();
                s.AddScoped<ICustomerDirectory, UnusableCustomerDirectory>();
                s.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(
                    typeof(ERP.Modules.Sales.AssemblyMarker).Assembly));
                s.AddScoped<IEventPublisher, RecordingEventPublisher>();
                s.AddScoped<ISalesService, SalesService>();
                extraServices?.Invoke(s);
            },
            registerConsumers);
    }

    private async Task<int> SeedOrderAsync(OrderStatus status = OrderStatus.Paid)
    {
        var customerId = await _fixture.CreateCustomerAsync($"Дзеркало {Guid.NewGuid():N}");
        return await _fixture.SeedSalesOrderAsync(customerId, 1000m, status);
    }

    private Task<Order> GetOrderAsync(int orderId) =>
        ReadModelTestSupport.WithSalesAsync(
            _fixture,
            db => db.Orders.AsNoTracking().SingleAsync(o => o.Id == orderId));

    /// <summary>Removes a seeded sales order (shared container hygiene).</summary>
    private async Task CleanupOrderAsync(int orderId)
    {
        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
        await db.Orders.Where(o => o.Id == orderId).ExecuteDeleteAsync();
    }

    // ---------- ShipmentSynced consumer ----------

    [Fact]
    public async Task ShipmentSynced_ConsumerAppliesMirrorFields_ToOrder()
    {
        var orderId = await SeedOrderAsync();
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);
        try
        {
            await using var provider = await StartSalesHarnessAsync(
                x => x.AddConsumer<SalesShipmentSyncedConsumer>());

            var harness = provider.GetRequiredService<ITestHarness>();
            var evt = new ShipmentSyncedIntegrationEvent
            {
                OrderId = orderId,
                TrackingNumber = "NP-MIRROR-1",
                ProviderId = providerId,
                DeliveryCost = 120m,
                DeliveryStatus = "Created",
            };
            await harness.Bus.Publish(evt);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentSyncedIntegrationEvent>(
                    c => c.Context.Message.MessageId == evt.MessageId),
                TimeSpan.FromSeconds(10),
                "The ShipmentSynced event was never consumed.");

            var order = await GetOrderAsync(orderId);
            Assert.Equal("NP-MIRROR-1", order.TrackingNumber);
            Assert.Equal(providerId, order.ShippingProviderId);
            Assert.Equal(120m, order.DeliveryCost);
            Assert.Equal(DeliveryStatus.Created, order.DeliveryStatus);
            // ShippedAt belongs to the Delivered fact / the Shipped transition.
            Assert.Null(order.ShippedAt);
        }
        finally
        {
            await CleanupOrderAsync(orderId);
        }
    }

    [Fact]
    public async Task ShipmentSynced_Redelivery_RestatesTheSameValues()
    {
        var orderId = await SeedOrderAsync();
        var providerId = await _fixture.GetDeliveryProviderIdAsync(DeliveryProviderCode.NovaPoshta);
        try
        {
            await using var provider = await StartSalesHarnessAsync(
                x => x.AddConsumer<SalesShipmentSyncedConsumer>());

            var harness = provider.GetRequiredService<ITestHarness>();
            var first = new ShipmentSyncedIntegrationEvent
            {
                OrderId = orderId,
                TrackingNumber = "NP-RED-1",
                ProviderId = providerId,
                DeliveryCost = 200m,
                DeliveryStatus = "InTransit",
            };
            await harness.Bus.Publish(first);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentSyncedIntegrationEvent>(
                    c => c.Context.Message.MessageId == first.MessageId),
                TimeSpan.FromSeconds(10),
                "The first ShipmentSynced delivery was never consumed.");

            // The redelivery is the same fact re-stated (new MessageId): the
            // mirror is an absolute write keyed by OrderId, never a conflict.
            var redelivery = new ShipmentSyncedIntegrationEvent
            {
                OrderId = orderId,
                TrackingNumber = "NP-RED-1",
                ProviderId = providerId,
                DeliveryCost = 200m,
                DeliveryStatus = "InTransit",
            };
            await harness.Bus.Publish(redelivery);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentSyncedIntegrationEvent>(
                    c => c.Context.Message.MessageId == redelivery.MessageId),
                TimeSpan.FromSeconds(10),
                "The redelivered ShipmentSynced event was never consumed.");

            var order = await GetOrderAsync(orderId);
            Assert.Equal("NP-RED-1", order.TrackingNumber);
            Assert.Equal(providerId, order.ShippingProviderId);
            Assert.Equal(200m, order.DeliveryCost);
            Assert.Equal(DeliveryStatus.InTransit, order.DeliveryStatus);
        }
        finally
        {
            await CleanupOrderAsync(orderId);
        }
    }

    [Fact]
    public async Task ShipmentSynced_UnknownStatus_LogsWarningAndSkips()
    {
        var orderId = await SeedOrderAsync();
        var syncedLogger = new RecordingLogger<SalesShipmentSyncedConsumer>();
        try
        {
            await using var provider = await StartSalesHarnessAsync(
                x => x.AddConsumer<SalesShipmentSyncedConsumer>(),
                s => s.AddScoped<ILogger<SalesShipmentSyncedConsumer>>(_ => syncedLogger));

            var harness = provider.GetRequiredService<ITestHarness>();
            var evt = new ShipmentSyncedIntegrationEvent
            {
                OrderId = orderId,
                TrackingNumber = "NP-UNKNOWN-1",
                ProviderId = 1,
                DeliveryCost = 50m,
                // Not a Sales DeliveryStatus member — version drift is
                // visible (warning), never silent and never applied (ADR 0004 §4).
                DeliveryStatus = "Teleported",
            };
            await harness.Bus.Publish(evt);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentSyncedIntegrationEvent>(
                    c => c.Context.Message.MessageId == evt.MessageId),
                TimeSpan.FromSeconds(10),
                "The ShipmentSynced event was never consumed.");

            Assert.Contains(LogLevel.Warning, syncedLogger.Levels);

            // The mirror was skipped: the order keeps its untouched fields.
            var order = await GetOrderAsync(orderId);
            Assert.Null(order.TrackingNumber);
            Assert.Equal(DeliveryStatus.None, order.DeliveryStatus);
        }
        finally
        {
            await CleanupOrderAsync(orderId);
        }
    }

    [Fact]
    public async Task ShipmentSynced_MissingOrder_LogsWarningAndAcks()
    {
        var orderId = Interlocked.Increment(ref _missingOrderCounter);
        var syncedLogger = new RecordingLogger<SalesShipmentSyncedConsumer>();

        await using var provider = await StartSalesHarnessAsync(
            x => x.AddConsumer<SalesShipmentSyncedConsumer>(),
            s => s.AddScoped<ILogger<SalesShipmentSyncedConsumer>>(_ => syncedLogger));

        var harness = provider.GetRequiredService<ITestHarness>();
        var evt = new ShipmentSyncedIntegrationEvent
        {
            OrderId = orderId,
            TrackingNumber = "NP-MISSING-1",
            ProviderId = 1,
            DeliveryCost = 50m,
            DeliveryStatus = "Created",
        };
        await harness.Bus.Publish(evt);
        await MessagingTestSupport.WaitUntilAsync(
            () => harness.Consumed.Any<ShipmentSyncedIntegrationEvent>(
                c => c.Context.Message.MessageId == evt.MessageId),
            TimeSpan.FromSeconds(10),
            "The ShipmentSynced event was never consumed.");

        // The consumer caught the KeyNotFoundException and logged a warning:
        // a missing order is data, never a retry/DLQ storm. Without the
        // catch, MassTransit swallows the exception and this logger would
        // stay silent.
        Assert.Contains(LogLevel.Warning, syncedLogger.Levels);
    }

    // ---------- ShipmentDelivered consumer ----------

    [Fact]
    public async Task ShipmentDelivered_ConsumerShipsThePaidOrder()
    {
        var orderId = await SeedOrderAsync();
        var shipmentId = Interlocked.Increment(ref _shipmentIdCounter);
        try
        {
            await using var provider = await StartSalesHarnessAsync(
                x => x.AddConsumer<SalesShipmentDeliveredConsumer>());

            var harness = provider.GetRequiredService<ITestHarness>();
            var evt = new ShipmentDeliveredIntegrationEvent
            {
                OrderId = orderId,
                ShipmentId = shipmentId,
            };
            await harness.Bus.Publish(evt);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentDeliveredIntegrationEvent>(
                    c => c.Context.Message.MessageId == evt.MessageId),
                TimeSpan.FromSeconds(10),
                "The ShipmentDelivered event was never consumed.");

            var order = await GetOrderAsync(orderId);
            // The transition guard and the ShippedAt stamp stay on the Sales
            // side — the consumer only asks for the move.
            Assert.Equal(OrderStatus.Shipped, order.Status);
            Assert.NotNull(order.ShippedAt);
        }
        finally
        {
            await CleanupOrderAsync(orderId);
        }
    }

    [Fact]
    public async Task ShipmentDelivered_PendingOrder_StaysPending()
    {
        var orderId = await SeedOrderAsync(OrderStatus.Pending);
        var deliveredLogger = new RecordingLogger<SalesShipmentDeliveredConsumer>();
        try
        {
            await using var provider = await StartSalesHarnessAsync(
                x => x.AddConsumer<SalesShipmentDeliveredConsumer>(),
                s => s.AddScoped<ILogger<SalesShipmentDeliveredConsumer>>(_ => deliveredLogger));

            var harness = provider.GetRequiredService<ITestHarness>();
            var evt = new ShipmentDeliveredIntegrationEvent
            {
                OrderId = orderId,
                ShipmentId = Interlocked.Increment(ref _shipmentIdCounter),
            };
            await harness.Bus.Publish(evt);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentDeliveredIntegrationEvent>(
                    c => c.Context.Message.MessageId == evt.MessageId),
                TimeSpan.FromSeconds(10),
                "The ShipmentDelivered event was never consumed.");

            // Sales only allows Paid -> Shipped: a Pending order survives the
            // Delivered report. Expected, not an alarm — the transition-rule
            // rejection stays at information level, never a warning.
            var order = await GetOrderAsync(orderId);
            Assert.Equal(OrderStatus.Pending, order.Status);
            Assert.Null(order.ShippedAt);
            Assert.DoesNotContain(LogLevel.Warning, deliveredLogger.Levels);
            Assert.Contains(LogLevel.Information, deliveredLogger.Levels);
        }
        finally
        {
            await CleanupOrderAsync(orderId);
        }
    }

    [Fact]
    public async Task ShipmentDelivered_RedeliveryOnShipped_IsNoOp()
    {
        var orderId = await SeedOrderAsync();
        var shipmentId = Interlocked.Increment(ref _shipmentIdCounter);
        try
        {
            await using var provider = await StartSalesHarnessAsync(
                x => x.AddConsumer<SalesShipmentDeliveredConsumer>());

            var harness = provider.GetRequiredService<ITestHarness>();
            var first = new ShipmentDeliveredIntegrationEvent
            {
                OrderId = orderId,
                ShipmentId = shipmentId,
            };
            await harness.Bus.Publish(first);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentDeliveredIntegrationEvent>(
                    c => c.Context.Message.MessageId == first.MessageId),
                TimeSpan.FromSeconds(10),
                "The first ShipmentDelivered delivery was never consumed.");

            var shipped = await GetOrderAsync(orderId);
            Assert.Equal(OrderStatus.Shipped, shipped.Status);
            var shippedAt = shipped.ShippedAt;
            Assert.NotNull(shippedAt);

            // The redelivery (new MessageId, same fact) hits the same-status
            // early return in UpdateOrderStatusAsync: no restamp, no error.
            var redelivery = new ShipmentDeliveredIntegrationEvent
            {
                OrderId = orderId,
                ShipmentId = shipmentId,
            };
            await harness.Bus.Publish(redelivery);
            await MessagingTestSupport.WaitUntilAsync(
                () => harness.Consumed.Any<ShipmentDeliveredIntegrationEvent>(
                    c => c.Context.Message.MessageId == redelivery.MessageId),
                TimeSpan.FromSeconds(10),
                "The redelivered ShipmentDelivered event was never consumed.");

            var after = await GetOrderAsync(orderId);
            Assert.Equal(OrderStatus.Shipped, after.Status);
            Assert.Equal(shippedAt, after.ShippedAt);
        }
        finally
        {
            await CleanupOrderAsync(orderId);
        }
    }

    [Fact]
    public async Task ShipmentDelivered_MissingOrder_LogsWarningAndAcks()
    {
        var orderId = Interlocked.Increment(ref _missingOrderCounter);
        var deliveredLogger = new RecordingLogger<SalesShipmentDeliveredConsumer>();

        await using var provider = await StartSalesHarnessAsync(
            x => x.AddConsumer<SalesShipmentDeliveredConsumer>(),
            s => s.AddScoped<ILogger<SalesShipmentDeliveredConsumer>>(_ => deliveredLogger));

        var harness = provider.GetRequiredService<ITestHarness>();
        var evt = new ShipmentDeliveredIntegrationEvent
        {
            OrderId = orderId,
            ShipmentId = Interlocked.Increment(ref _shipmentIdCounter),
        };
        await harness.Bus.Publish(evt);
        await MessagingTestSupport.WaitUntilAsync(
            () => harness.Consumed.Any<ShipmentDeliveredIntegrationEvent>(
                c => c.Context.Message.MessageId == evt.MessageId),
            TimeSpan.FromSeconds(10),
            "The ShipmentDelivered event was never consumed.");

        Assert.Contains(LogLevel.Warning, deliveredLogger.Levels);
    }
}
