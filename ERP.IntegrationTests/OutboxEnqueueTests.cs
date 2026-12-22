using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Sales;
using ERP.Core.Data;
using ERP.Modules.Sales.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 23, Step 3: write paths queue their side effects through
/// <see cref="ERP.Core.Services.IOutbox"/> instead of publishing them inline.
/// The fixture's HTTP client drains one processor cycle after every write, so
/// <c>ProcessedAt</c> here also proves the queued row was actually delivered.
/// Stage 30 Крок 6: the publisher journals integration contracts (decision
/// D1), so the rows asserted here are contract-shaped; delivery still reaches
/// the legacy handlers through the bridge dispatcher.
/// </summary>
[Collection("integration")]
public class OutboxEnqueueTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    [Fact]
    public async Task CreateOrder_EnqueuesCommittedEventAndProcessorMarksIt()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var (orderId, tag, itemId) = await CreateStockedOrderAsync(client, quantity: 2);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var row = await db.OutboxMessages
            .AsNoTracking()
            .SingleAsync(m =>
                m.Type == typeof(OrderCommittedIntegrationEvent).FullName
                && m.Payload.Contains(OrderPayloadFragment(orderId)));

        Assert.NotNull(row.ProcessedAt);
        Assert.Null(row.Error);
        Assert.Equal(0, row.Retries);
        Assert.Contains(tag, row.Payload);

        // The queued row reached Finance: the invoice is created by the
        // OrderCommittedEvent handler in the processor's fresh scope.
        var invoiceExists = await scope.ServiceProvider
            .GetRequiredService<ERP.Modules.Finance.Data.FinanceDbContext>()
            .Invoices.AsNoTracking()
            .AnyAsync(i => i.OrderId == orderId);
        Assert.True(invoiceExists);

        await CleanupOutboxAsync(db, orderId, itemId);
    }

    [Fact]
    public async Task FailedOrder_LeavesNoCommittedOutboxRow()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(
            client, $"WH-ob-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(
            client, $"Товар {tag}");
        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");

        // No stock was posted, so OrderCreatedEvent throws inside the Sales
        // transaction and the order rolls back before the outbox enqueue.
        var response = await client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        Assert.False(response.IsSuccessStatusCode);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        Assert.False(await db.OutboxMessages
            .AsNoTracking()
            .AnyAsync(m =>
                m.Type == typeof(OrderCommittedIntegrationEvent).FullName
                && m.Payload.Contains(tag)));
    }

    [Fact]
    public async Task CancelOrder_EnqueuesBothCommittedEvents()
    {
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var (orderId, _, itemId) = await CreateStockedOrderAsync(client, quantity: 1);

        var cancel = await client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status",
            new { status = (int)OrderStatus.Cancelled });
        cancel.EnsureSuccessStatusCode();

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var rows = await db.OutboxMessages
            .AsNoTracking()
            .Where(m => m.Payload.Contains(OrderPayloadFragment(orderId)))
            .ToListAsync();

        Assert.Contains(rows, r => r.Type == typeof(OrderCancelledIntegrationEvent).FullName);
        Assert.Contains(rows, r => r.Type == typeof(OrderStatusChangedIntegrationEvent).FullName);
        Assert.All(rows, r => Assert.NotNull(r.ProcessedAt));

        await CleanupOutboxAsync(db, orderId, itemId);
    }

    [Fact]
    public async Task CreateOrder_JournalsContractRowsWithVerifiablePayloads()
    {
        // Stage 30 Крок 6: IEventPublisher journals the contract itself
        // (decision D1) — the row type is the contract's CLR name and the
        // payload round-trips through the contract shape, not the legacy
        // notification. The bus-only creation fact (decision D3) rides the
        // same journal.
        var client = _fixture.Client;
        await ReadModelTestSupport.LoginAsManagerAsync(_fixture, client);

        var (orderId, _, itemId) = await CreateStockedOrderAsync(client, quantity: 2);

        using var scope = _fixture.Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();

        var rows = await db.OutboxMessages
            .AsNoTracking()
            .Where(m => m.Payload.Contains(OrderPayloadFragment(orderId)))
            .ToListAsync();

        var committed = rows.Single(m =>
            m.Type == typeof(OrderCommittedIntegrationEvent).FullName);
        var committedPayload = JsonSerializer.Deserialize<OrderCommittedIntegrationEvent>(
            committed.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.NotNull(committedPayload);
        Assert.Equal(orderId, committedPayload.OrderId);
        Assert.Equal(2, committedPayload.Items.Sum(i => i.Quantity));
        Assert.Contains(itemId, committedPayload.Items.Select(i => i.ItemId));
        Assert.Contains(rows, m =>
            m.Type == typeof(OrderSubmittedIntegrationEvent).FullName);

        await CleanupOutboxAsync(db, orderId, itemId);
    }

    private async Task<(int OrderId, string Tag, int ItemId)> CreateStockedOrderAsync(
        HttpClient client, int quantity)
    {
        var tag = ReadModelTestSupport.NewTag();
        var warehouseId = await ReadModelTestSupport.CreateWarehouseAsync(
            client, $"WH-ob-{tag}");
        var itemId = await ReadModelTestSupport.CreateItemAsync(
            client, $"Товар {tag}", basePrice: 150m);
        await ReadModelTestSupport.AdjustAsync(client, warehouseId, itemId, 10);
        var customerId = await _fixture.CreateCustomerAsync($"Клієнт {tag}");

        var orderId = await ReadModelTestSupport.CreateOrderAsync(
            client, warehouseId, customerId, itemId, quantity);

        return (orderId, tag, itemId);
    }

    private static string OrderPayloadFragment(int orderId)
        => $"\"orderId\":{orderId},";

    private static async Task CleanupOutboxAsync(
        CoreDbContext db, int orderId, int itemId)
    {
        await db.OutboxMessages
            .Where(m => m.Payload.Contains(OrderPayloadFragment(orderId))
                || m.Payload.Contains($"\"itemId\":{itemId},"))
            .ExecuteDeleteAsync();
    }
}
