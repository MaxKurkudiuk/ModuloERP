using System.Net.Http.Headers;
using System.Net.Http.Json;
using ERP.Contracts.Sales;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Finance.Data;
using MassTransit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 7: the consume half of the broker path. Orders flow through
/// the broker-mode app into the shared test broker; the module consumers
/// (Finance invoice, Inventory stock return) must apply exactly once. The
/// redelivery cases replay the journaled contract (same MessageId) over the
/// bus: business-level idempotency (Invoices.OrderId, the ORD-{orderId}
/// movement Reference) is the Крок 7 contract — MT inbox dedup is a known
/// gap deferred to Stage 33+.
/// </summary>
[Collection("integration")]
public class MessagingConsumeTests : IAsyncLifetime
{
    private const string QueuePrefix = "consume-tests";

    private readonly TestFixture _fixture;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public MessagingConsumeTests(TestFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        _factory = MessagingTestSupport.CreateBrokerFactory(
            _fixture, QueuePrefix,
            _fixture.RabbitMqHost, _fixture.RabbitMqAmqpPort, _fixture.RabbitMqManagementPort);

        var token = await _fixture.LoginAsManagerAsync();
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task OrderCommitted_CreatesTheInvoiceExactlyOnce()
    {
        var (itemId, warehouseId) = await MessagingTestSupport.SeedSaleContextAsync(
            _factory, _client, stock: 10, "TEST-CON");
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderId = await CreateOrderAsync(warehouseId, customerId, itemId, quantity: 3);

        await MessagingTestSupport.DrainOutboxAsync(_factory);

        // The Finance consumer runs after the publish reaches its queue; poll
        // for the invoice instead of sleeping a fixed delay.
        await MessagingTestSupport.WaitUntilAsync(
            async () => await CountInvoicesAsync(orderId) == 1,
            TimeSpan.FromSeconds(30),
            $"The Finance consumer should create the invoice for order {orderId} " +
            "from OrderCommittedIntegrationEvent.");

        Assert.Equal(1, await CountInvoicesAsync(orderId));
    }

    [Fact]
    public async Task RedeliveredOrderCommitted_DoesNotCreateASecondInvoice()
    {
        var (itemId, warehouseId) = await MessagingTestSupport.SeedSaleContextAsync(
            _factory, _client, stock: 10, "TEST-CON-REDELIVER");
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderId = await CreateOrderAsync(warehouseId, customerId, itemId, quantity: 2);

        await MessagingTestSupport.DrainOutboxAsync(_factory);
        await MessagingTestSupport.WaitUntilAsync(
            async () => await CountInvoicesAsync(orderId) == 1,
            TimeSpan.FromSeconds(30),
            "The first delivery should create the invoice.");

        // Redelivery of the same envelope: replay the journaled contract (same
        // MessageId) over the bus. The Invoices.OrderId idempotency check must
        // absorb it — the consumer logs a skip, no second document.
        var contract = (await MessagingTestSupport
            .LoadJournaledContractsAsync<OrderCommittedIntegrationEvent>(_factory))
            .Single(c => c.OrderId == orderId);

        await RepublishAsync(contract);

        // Negative-assertion window: the no-op consumer acks quickly; a
        // duplicate would show up as a second invoice row.
        await Task.Delay(TimeSpan.FromSeconds(2.5));
        Assert.Equal(1, await CountInvoicesAsync(orderId));
    }

    [Fact]
    public async Task RedeliveredOrderCancelled_DoesNotDuplicateTheStockReturn()
    {
        var (itemId, warehouseId) = await MessagingTestSupport.SeedSaleContextAsync(
            _factory, _client, stock: 10, "TEST-CON-CANCEL");
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderId = await CreateOrderAsync(warehouseId, customerId, itemId, quantity: 4);

        // Cancel: the in-transaction legacy handler restores the stock (the
        // rollback-coupled compensation, Reference ORD-{orderId}), then the
        // post-commit cancellation fact is journaled and drained to the
        // Inventory consumer — whose Reference check no-ops on the same fact.
        var cancel = await _client.PatchAsJsonAsync(
            $"/api/orders/{orderId}/status", new { status = 3 }); // 3 = Cancelled
        cancel.EnsureSuccessStatusCode();
        await MessagingTestSupport.DrainOutboxAsync(_factory);

        await MessagingTestSupport.WaitUntilAsync(
            async () => await GetStockAsync(warehouseId, itemId) == 10,
            TimeSpan.FromSeconds(30),
            "The cancellation should restore the stock exactly once.");

        var movementsBefore = await CountOrderMovementsAsync(orderId, itemId);

        // Redelivery of the same envelope: both idempotency guards (the
        // ORD-{orderId} Reference, written by the in-transaction handler) must
        // keep the return a no-op.
        var contract = (await MessagingTestSupport
            .LoadJournaledContractsAsync<OrderCancelledIntegrationEvent>(_factory))
            .Single(c => c.OrderId == orderId);

        await RepublishAsync(contract);

        await Task.Delay(TimeSpan.FromSeconds(2.5));
        Assert.Equal(10, await GetStockAsync(warehouseId, itemId));
        Assert.Equal(movementsBefore, await CountOrderMovementsAsync(orderId, itemId));
    }

    /// <summary>Re-publishes a contract over the app's bus (same MessageId).</summary>
    private async Task RepublishAsync<T>(T contract) where T : class
    {
        using var scope = _factory.Services.CreateScope();
        var publishEndpoint = scope.ServiceProvider.GetRequiredService<IPublishEndpoint>();
        await publishEndpoint.Publish(contract);
    }

    private async Task<int> CreateOrderAsync(int warehouseId, int customerId, int itemId, int quantity)
    {
        var response = await _client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity } },
        });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>())
            .GetProperty("id").GetInt32();
    }

    private async Task<int> CountInvoicesAsync(int orderId)
    {
        using var scope = _factory.Services.CreateScope();
        var finance = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        return await finance.Invoices.CountAsync(i => i.OrderId == orderId);
    }

    private async Task<int> GetStockAsync(int warehouseId, int itemId)
    {
        using var scope = _factory.Services.CreateScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var stock = await inventory.Stocks
            .FirstOrDefaultAsync(s => s.WarehouseId == warehouseId && s.ItemId == itemId);
        return stock?.Quantity ?? 0;
    }

    /// <summary>
    /// Movements attributed to the order (the "Замовлення #{orderId}" actor):
    /// the creation outbound and the cancellation return inbound. A redelivery
    /// must not add any.
    /// </summary>
    private async Task<int> CountOrderMovementsAsync(int orderId, int itemId)
    {
        using var scope = _factory.Services.CreateScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        return await inventory.StockMovements
            .CountAsync(m => m.ItemId == itemId && m.CreatedBy == $"Замовлення #{orderId}");
    }
}
