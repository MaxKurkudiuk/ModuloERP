using ERP.Contracts.Sales;
using ERP.Modules.Finance.Consumers;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.DTOs;
using ERP.Modules.Finance.Enums;
using ERP.Modules.Finance.Services;
using MassTransit;
using MassTransit.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 5: the Finance integration consumers (OrderCommitted invoice
/// creation, OrderStatusChanged fiscal receipt) against the shared container.
/// The fiscal consumer is exercised against a recording stub — the real
/// IFiscalService talks to the ПРРО stub server through the host, and these
/// tests only need to pin the consumer's trigger and idempotency contract.
/// </summary>
[Collection("integration")]
public class FinanceConsumerTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    // Synthetic ids: order and item ids are plain ints referenced by the
    // invoice rows; the high range never collides with real data in the
    // shared container.
    private static int _invoiceOrderCounter = 740_000_000;
    private static int _invoiceItemCounter = 745_000_000;
    private static int _fiscalOrderCounter = 750_000_000;

    /// <summary>
    /// Records IssueReceiptAsync calls; the other members are never reached
    /// by the consumer under test.
    /// </summary>
    private sealed class RecordingFiscalService : IFiscalService
    {
        public List<int> IssuedOrderIds { get; } = [];

        public Task<FiscalReceiptDto> IssueReceiptAsync(int orderId, CancellationToken cancellationToken = default)
        {
            IssuedOrderIds.Add(orderId);
            return Task.FromResult(new FiscalReceiptDto { OrderId = orderId });
        }

        public Task<FiscalReceiptDto> ReissueReceiptAsync(int receiptId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<PagedResult<FiscalReceiptDto>> GetReceiptsAsync(FiscalReceiptQuery query)
            => throw new NotSupportedException();

        public Task<FiscalReceiptDto> GetReceiptAsync(int id)
            => throw new NotSupportedException();
    }

    [Fact]
    public async Task OrderCommitted_ConsumerCreatesInvoice_RepeatedCallSkips()
    {
        var orderId = Interlocked.Increment(ref _invoiceOrderCounter);
        var itemId = Interlocked.Increment(ref _invoiceItemCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddDbContext<FinanceDbContext>(o => o.UseNpgsql(_fixture.ConnectionString));
                s.AddScoped<IInvoiceCreationService, InvoiceCreationService>();
                // Stage 31 Крок 2 (ADR 0003): the consumer records the
                // committed-order projection next to the invoice.
                s.AddScoped<ICommittedOrderProjectionService, CommittedOrderProjectionService>();
            },
            x => x.AddConsumer<FinanceOrderCommittedConsumer>());

        var message = new OrderCommittedIntegrationEvent
        {
            OrderId = orderId,
            CustomerName = $"Клієнт {Guid.NewGuid():N}",
            CustomerInfo = """{"name":"Тест","phone":"+380000000000"}""",
            Subtotal = 1000m,
            TotalAmount = 1000m,
            Items =
            [
                new OrderLineSnapshot { ItemId = itemId, Code = "T-1", Name = "Товар", Quantity = 2, UnitPrice = 500m },
            ],
        };

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(message);
        Assert.True(await harness.Consumed.Any<OrderCommittedIntegrationEvent>());

        int invoiceId;
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();

            var invoice = await db.Invoices.AsNoTracking()
                .SingleAsync(i => i.OrderId == orderId);
            Assert.Equal(InvoiceStatus.Issued, invoice.Status);
            Assert.Equal($"INV-{invoice.IssuedAt:yyyy}-{orderId:D6}", invoice.Number);
            Assert.Equal(1000m, invoice.TotalAmount);
            invoiceId = invoice.Id;
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();

            var item = await db.InvoiceItems.AsNoTracking()
                .SingleAsync(i => i.InvoiceId == invoiceId);
            Assert.Equal(1000m, item.LineTotal);
            Assert.Equal("T-1", item.ItemCode);

            // Stage 31 Крок 2: the same event fills Finance's committed-order
            // projection — the /sync repair and fiscal data source.
            var projection = await db.CommittedOrders.AsNoTracking()
                .SingleAsync(o => o.OrderId == orderId);
            Assert.Equal(1000m, projection.TotalAmount);

            var projectionLine = await db.CommittedOrderLines.AsNoTracking()
                .SingleAsync(l => l.OrderId == orderId);
            Assert.Equal("T-1", projectionLine.Code);
            Assert.Equal(2, projectionLine.Quantity);
        }

        // Repeated delivery: the OrderId exists-check skips (the same code
        // path the consumer runs).
        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var service = scope.ServiceProvider.GetRequiredService<IInvoiceCreationService>();
            await service.CreateForOrderAsync(new InvoiceCreationData
            {
                OrderId = orderId,
                CustomerName = "Інше ім'я",
                IssuedAt = DateTime.UtcNow,
                Subtotal = 1000m,
                TotalAmount = 1000m,
            });

            // The projection is idempotent the same way: a redelivered event
            // carries the identical immutable snapshot and is a logged no-op.
            var projectionService = scope.ServiceProvider.GetRequiredService<ICommittedOrderProjectionService>();
            await projectionService.RecordAsync(new CommittedOrderProjectionData
            {
                OrderId = orderId,
                CustomerName = "Інше ім'я",
                Subtotal = 1000m,
                TotalAmount = 1000m,
                CommittedAt = DateTime.UtcNow,
            });
        }

        using (var scope = _fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
            var count = await db.Invoices.AsNoTracking().CountAsync(i => i.OrderId == orderId);
            Assert.Equal(1, count);

            var projectionCount = await db.CommittedOrders.AsNoTracking()
                .CountAsync(o => o.OrderId == orderId);
            Assert.Equal(1, projectionCount);
        }
    }

    [Fact]
    public async Task OrderStatusChanged_Paid_IssuesFiscalReceipt()
    {
        var fiscal = new RecordingFiscalService();
        var orderId = Interlocked.Increment(ref _fiscalOrderCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s => s.AddSingleton<IFiscalService>(fiscal),
            x => x.AddConsumer<FinanceOrderStatusChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            OldStatus = "Pending",
            NewStatus = "Paid",
        });
        Assert.True(await harness.Consumed.Any<OrderStatusChangedIntegrationEvent>());

        Assert.Equal([orderId], fiscal.IssuedOrderIds);
    }

    [Fact]
    public async Task OrderStatusChanged_Shipped_DoesNotIssueReceipt()
    {
        var fiscal = new RecordingFiscalService();
        var orderId = Interlocked.Increment(ref _fiscalOrderCounter);

        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s => s.AddSingleton<IFiscalService>(fiscal),
            x => x.AddConsumer<FinanceOrderStatusChangedConsumer>());

        var harness = provider.GetRequiredService<ITestHarness>();
        await harness.Bus.Publish(new OrderStatusChangedIntegrationEvent
        {
            OrderId = orderId,
            OldStatus = "Paid",
            NewStatus = "Shipped",
        });
        Assert.True(await harness.Consumed.Any<OrderStatusChangedIntegrationEvent>());

        Assert.Empty(fiscal.IssuedOrderIds);
    }
}
