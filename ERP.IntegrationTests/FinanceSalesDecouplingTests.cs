using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Common;
using ERP.Contracts.Core;
using ERP.Contracts.Finance;
using ERP.Contracts.Sales;
using ERP.Core.Contracts;
using ERP.Core.Data;
using ERP.Core.Messaging;
using ERP.Core.Services;
using ERP.Modules.Finance.Data;
using ERP.Modules.Sales.Consumers;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.Entities;
using ERP.Modules.Sales.Services;
using MassTransit;
using MassTransit.Testing;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 31 Крок 2 (ADR 0003): the Finance ↔ Sales decoupling.
/// <para>
/// HTTP half (InProcess host): paying/voiding an invoice returns 200 with the
/// updated invoice and <c>paymentSyncPending = true</c>, and journals the
/// InvoicePaid/InvoiceVoided contract row (decision D1 — the InProcess bridge
/// has no counterpart for bus-only facts, so the order sync honestly stays
/// pending until a bus mode consumes the event).
/// </para>
/// <para>
/// Consumer half (harness bus over the shared database): the Sales
/// InvoicePaid/InvoiceVoided consumers apply Order.PaymentStatus through
/// <see cref="ISalesService.UpdateOrderPaymentStatusAsync"/> and republish
/// PaymentStatusChangedIntegrationEvent; redelivery is a state-based no-op
/// (no duplicate republish); a missing order is logged and acked, never a
/// retry storm.
/// </para>
/// </summary>
[Collection("integration")]
public class FinanceSalesDecouplingTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids for the missing-order test: the high range never
    // collides with real data in the shared container.
    private static int _missingOrderCounter = 760_000_000;

    /// <summary>Captures the events the Sales services publish.</summary>
    private sealed class RecordingEventPublisher : IEventPublisher
    {
        public List<IntegrationEvent> Published { get; } = [];

        public Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
            where T : IntegrationEvent
        {
            Published.Add(message);
            return Task.CompletedTask;
        }
    }

    /// <summary>The pricing directory is never reached by the payment path.</summary>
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
    /// Records log levels so the missing-order test can pin the consumer's
    /// log-and-ack policy: without the KeyNotFoundException catch, MassTransit
    /// would swallow the exception and this logger would stay silent.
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
    /// Registers the Sales module services the invoice consumers need, on the
    /// shared Testcontainers database: real SalesService over real DbContexts,
    /// a recording publisher, stubs for the dependencies the payment path
    /// never touches.
    /// </summary>
    private async Task<ServiceProvider> StartSalesHarnessAsync(
        RecordingEventPublisher publisher,
        Action<IBusRegistrationConfigurator> registerConsumers,
        Action<IServiceCollection>? extraServices = null)
    {
        return await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddDbContext<SalesDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                s.AddDbContext<CoreDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                // Stage 31 Крок 4: SalesService reads catalog prices/names
                // through the read contract instead of CoreDbContext — the
                // harness needs the in-process reader over the shared DB.
                s.AddScoped<ICatalogReader, CoreCatalogReader>();
                s.AddScoped<ICustomerDirectory, UnusableCustomerDirectory>();
                s.AddMediatR(cfg => cfg.RegisterServicesFromAssembly(
                    typeof(ERP.Modules.Sales.AssemblyMarker).Assembly));
                s.AddScoped<IEventPublisher>(_ => publisher);
                s.AddScoped<ISalesService, SalesService>();
                extraServices?.Invoke(s);
            },
            registerConsumers);
    }

    /// <summary>
    /// A real order through the API (Pending/Unpaid, invoice + projection
    /// created by the committed event) — the consumers' natural-key targets.
    /// Logs in first so the test never depends on execution order.
    /// </summary>
    private async Task<int> CreateRealOrderAsync(string tagPrefix)
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);
        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(
            client, $"WH-{tagPrefix}-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(
            client, $"Товар {tag}", basePrice: 300m);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 5);
        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");
        return await ReadModelTestSupport.CreateOrderAsync(
            client, warehouseId, customerId, itemId, 1);
    }

    private Task<PaymentStatus> GetPaymentStatusAsync(int orderId)
        => ReadModelTestSupport.WithSalesAsync(
            _fixture,
            db => db.Orders.AsNoTracking()
                .Where(o => o.Id == orderId)
                .Select(o => o.PaymentStatus)
                .SingleAsync());

    // ---------- HTTP half: journal + paymentSyncPending ----------

    [Fact]
    public async Task PayInvoice_JournalsInvoicePaid_AndFlagsSyncPending()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var orderId = await CreateRealOrderAsync("dec-pay");
        int invoiceId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            invoiceId = await finance.Invoices.AsNoTracking()
                .Where(i => i.OrderId == orderId)
                .Select(i => i.Id)
                .SingleAsync();
        }

        var response = await client.PatchAsJsonAsync(
            $"/api/finance/invoices/{invoiceId}/status", new { status = "Paid" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        // InvoiceDto.Status carries a JsonStringEnumConverter attribute.
        Assert.Equal("Paid", body.GetProperty("status").GetString());
        // ADR 0003: the response never guarantees the synchronous order update.
        Assert.True(body.GetProperty("paymentSyncPending").GetBoolean());

        // The payment fact is journaled (decision D1). InProcess closes the
        // row through the bridge (bus-only → no legacy counterpart); the row
        // must exist, carry the invoice payload and be processed.
        using var scope2 = _fixture.Factory.Services.CreateScope();
        var core = scope2.ServiceProvider.GetRequiredService<CoreDbContext>();
        var row = await core.OutboxMessages.AsNoTracking()
            .SingleAsync(m =>
                m.Type == typeof(InvoicePaidIntegrationEvent).FullName
                && m.Payload.Contains($"\"orderId\":{orderId},"));
        Assert.NotNull(row.ProcessedAt);

        var payload = JsonSerializer.Deserialize<InvoicePaidIntegrationEvent>(
            row.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(payload);
        Assert.Equal(invoiceId, payload.InvoiceId);
        Assert.Equal(300m, payload.Amount);
        Assert.Equal("UAH", payload.Currency);

        // The order syncs only through the bus (InProcess has no consumer for
        // the bus-only fact) — the response honestly flagged it.
        Assert.Equal(PaymentStatus.Unpaid, await GetPaymentStatusAsync(orderId));
    }

    [Fact]
    public async Task VoidInvoice_JournalsInvoiceVoided_AndFlagsSyncPending()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var orderId = await CreateRealOrderAsync("dec-void");
        int invoiceId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            invoiceId = await finance.Invoices.AsNoTracking()
                .Where(i => i.OrderId == orderId)
                .Select(i => i.Id)
                .SingleAsync();
        }

        var response = await client.PatchAsJsonAsync(
            $"/api/finance/invoices/{invoiceId}/status", new { status = "Void" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Void", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("paymentSyncPending").GetBoolean());

        using var scope2 = _fixture.Factory.Services.CreateScope();
        var core = scope2.ServiceProvider.GetRequiredService<CoreDbContext>();
        var row = await core.OutboxMessages.AsNoTracking()
            .SingleAsync(m =>
                m.Type == typeof(InvoiceVoidedIntegrationEvent).FullName
                && m.Payload.Contains($"\"orderId\":{orderId},"));
        Assert.NotNull(row.ProcessedAt);
    }

    // ---------- Consumer half: harness bus over the shared database ----------

    [Fact]
    public async Task InvoicePaid_ConsumerAppliesPaid_AndRepublishesChanged()
    {
        var orderId = await CreateRealOrderAsync("dec-con");
        var publisher = new RecordingEventPublisher();

        await using var provider = await StartSalesHarnessAsync(
            publisher,
            x => x.AddConsumer<SalesInvoicePaidConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new InvoicePaidIntegrationEvent
        {
            InvoiceId = 900_001,
            OrderId = orderId,
            Amount = 300m,
            Currency = "UAH",
        });
        Assert.True(await harness.Consumed.Any<InvoicePaidIntegrationEvent>());

        Assert.Equal(PaymentStatus.Paid, await GetPaymentStatusAsync(orderId));

        var changed = Assert.Single(
            publisher.Published.OfType<PaymentStatusChangedIntegrationEvent>());
        Assert.Equal(orderId, changed.OrderId);
        Assert.Equal("Unpaid", changed.OldPaymentStatus);
        Assert.Equal("Paid", changed.NewPaymentStatus);
    }

    [Fact]
    public async Task InvoicePaid_Redelivery_IsStateBasedNoOp_NoDuplicateRepublish()
    {
        var orderId = await CreateRealOrderAsync("dec-red");
        var publisher = new RecordingEventPublisher();

        await using var provider = await StartSalesHarnessAsync(
            publisher,
            x => x.AddConsumer<SalesInvoicePaidConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new InvoicePaidIntegrationEvent
        {
            InvoiceId = 900_002,
            OrderId = orderId,
            Amount = 300m,
        });

        // Wait for the first delivery to complete before the redelivery: the
        // in-memory transport delivers back-to-back publishes concurrently,
        // and two concurrent Unpaid readers would both transition (the
        // state-based no-op serialises SEQUENTIAL redeliveries — the
        // RabbitMQ prefetch serialises real deliveries the same way;
        // MessageId-level dedup is deferred to Stage 33+, per the
        // MessagingExtension policy). Polling the state makes the contract
        // deterministic instead of racing the harness.
        await MessagingTestSupport.WaitUntilAsync(
            async () => await GetPaymentStatusAsync(orderId) == PaymentStatus.Paid,
            TimeSpan.FromSeconds(10),
            $"Order {orderId} never reached Paid.");

        // The redelivery arrives while the order is already Paid.
        var redelivery = new InvoicePaidIntegrationEvent
        {
            InvoiceId = 900_002,
            OrderId = orderId,
            Amount = 300m,
        };
        await harness.Bus.Publish(redelivery);
        await MessagingTestSupport.WaitUntilAsync(
            () => harness.Consumed.Any<InvoicePaidIntegrationEvent>(
                c => c.Context.Message.MessageId == redelivery.MessageId),
            TimeSpan.FromSeconds(10),
            "The redelivered event was never consumed.");

        Assert.Equal(PaymentStatus.Paid, await GetPaymentStatusAsync(orderId));

        // The redelivery hit the same-status early return: no write and no
        // second PaymentStatusChangedIntegrationEvent.
        Assert.Single(publisher.Published.OfType<PaymentStatusChangedIntegrationEvent>());
    }

    [Fact]
    public async Task InvoiceVoided_Consumer_MapsToUnpaid()
    {
        var orderId = await CreateRealOrderAsync("dec-vdc");
        var publisher = new RecordingEventPublisher();

        await using var provider = await StartSalesHarnessAsync(
            publisher,
            x => x.AddConsumer<SalesInvoiceVoidedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new InvoiceVoidedIntegrationEvent
        {
            InvoiceId = 900_003,
            OrderId = orderId,
            Reason = "Ручне сторнування інвойсу",
        });
        Assert.True(await harness.Consumed.Any<InvoiceVoidedIntegrationEvent>());

        // A voided Issued invoice leaves the Unpaid order Unpaid (the
        // no-op path also skips the republish). The mapping is pinned: a
        // Cancelled mapping would be a legal transition and flip the state.
        Assert.Equal(PaymentStatus.Unpaid, await GetPaymentStatusAsync(orderId));
        Assert.Empty(publisher.Published.OfType<PaymentStatusChangedIntegrationEvent>());
    }

    [Fact]
    public async Task InvoicePaid_MissingOrder_LogsWarningAndAcks()
    {
        var orderId = Interlocked.Increment(ref _missingOrderCounter);
        var publisher = new RecordingEventPublisher();
        var paidLogger = new RecordingLogger<SalesInvoicePaidConsumer>();

        await using var provider = await StartSalesHarnessAsync(
            publisher,
            x => x.AddConsumer<SalesInvoicePaidConsumer>(),
            s => s.AddScoped<ILogger<SalesInvoicePaidConsumer>>(_ => paidLogger));

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new InvoicePaidIntegrationEvent
        {
            InvoiceId = 900_004,
            OrderId = orderId,
            Amount = 300m,
        });
        Assert.True(await harness.Consumed.Any<InvoicePaidIntegrationEvent>());

        // The consumer caught the KeyNotFoundException and logged a warning:
        // a missing order is data, never a retry/DLQ storm. Without the
        // catch, MassTransit swallows the exception and this logger stays
        // silent.
        Assert.Contains(LogLevel.Warning, paidLogger.Levels);
        Assert.Empty(publisher.Published);
    }

    [Fact]
    public async Task InvoicePaid_TerminalCancelledOrder_PropagatesWithoutStateChange()
    {
        var orderId = await CreateRealOrderAsync("dec-term");
        var publisher = new RecordingEventPublisher();

        await using var provider = await StartSalesHarnessAsync(
            publisher,
            x => x.AddConsumer<SalesInvoicePaidConsumer>());

        // The terminal Cancelled state is unreachable through the application
        // flow (cancelling an order resets PaymentStatus to Unpaid), so seed
        // it directly — the pin protects the transition contract for data
        // corrections and a future cancellation saga.
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var salesDb = scope.ServiceProvider.GetRequiredService<SalesDbContext>();
            var order = await salesDb.Orders.SingleAsync(o => o.Id == orderId);
            order.PaymentStatus = PaymentStatus.Cancelled;
            await salesDb.SaveChangesAsync();
        }

        var harness = provider.GetRequiredService<ITestHarness>();
        var evt = new InvoicePaidIntegrationEvent
        {
            InvoiceId = 900_005,
            OrderId = orderId,
            Amount = 300m,
        };
        await harness.Bus.Publish(evt);

        // The delivery is attempted; the transition rule rejects
        // Cancelled → Paid and the consumer deliberately does NOT catch the
        // InvalidOperationException — it propagates through bounded retry to
        // the DLQ so the anomaly stays visible for ops, instead of being
        // silently acked like a missing order.
        await MessagingTestSupport.WaitUntilAsync(
            () => harness.Consumed.Any<InvoicePaidIntegrationEvent>(
                c => c.Context.Message.MessageId == evt.MessageId),
            TimeSpan.FromSeconds(10),
            "The event was never delivered.");

        Assert.Equal(PaymentStatus.Cancelled, await GetPaymentStatusAsync(orderId));
        Assert.Empty(publisher.Published.OfType<PaymentStatusChangedIntegrationEvent>());
    }
}
