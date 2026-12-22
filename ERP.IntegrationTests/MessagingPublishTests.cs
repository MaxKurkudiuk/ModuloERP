using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ERP.Contracts.Sales;
using MassTransit;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 7: the publish half of the broker path. Real orders flow
/// through the app (Messaging:Mode=Broker) into the shared test broker, and a
/// standalone capture bus records OrderSubmittedIntegrationEvent — the one
/// order fact with no production consumer, so its capture queue is the
/// deterministic observation point. The InProcess case pins decision D1's
/// other half: the journal still fills, but nothing reaches the broker.
/// </summary>
[Collection("integration")]
public class MessagingPublishTests : IAsyncLifetime
{
    private const string QueuePrefix = "publish-tests";
    private const string CapturePrefix = "publish-capture";

    private readonly TestFixture _fixture;

    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private ServiceProvider _captureProvider = null!;
    private IBusControl _captureBus = null!;
    private readonly ConcurrentBag<CapturedOrderSubmitted> _captured = new();

    public MessagingPublishTests(TestFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        _factory = MessagingTestSupport.CreateBrokerFactory(
            _fixture, QueuePrefix,
            _fixture.RabbitMqHost, _fixture.RabbitMqAmqpPort, _fixture.RabbitMqManagementPort);

        // The token comes from the shared fixture: same database and JWT
        // settings, so it is valid against this factory's host too.
        var token = await _fixture.LoginAsManagerAsync();
        _client = _factory.CreateClient();
        _client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        // Standalone capture bus: MassTransit binds its queue to the
        // OrderSubmittedIntegrationEvent type exchange, so everything the app
        // publishes there is recorded verbatim (envelope id, payload, routing).
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_captured);
        services.AddMassTransit(x =>
        {
            x.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(CapturePrefix));
            x.AddConsumer<OrderSubmittedCaptureConsumer>();
            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(_fixture.RabbitMqHost, (ushort)_fixture.RabbitMqAmqpPort, "/", h =>
                {
                    h.Username(TestFixture.RabbitMqTestUsername);
                    h.Password(TestFixture.RabbitMqTestPassword);
                });
                cfg.ConfigureEndpoints(context);
            });
        });

        _captureProvider = services.BuildServiceProvider();
        _captureBus = _captureProvider.GetRequiredService<IBusControl>();
        await _captureBus.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _captureBus.StopAsync();
        await _captureProvider.DisposeAsync();
        _client.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task CreateOrder_PublishesOrderSubmitted_WithTheContractMessageId()
    {
        // Arrange: item, warehouse, 10 units, customer (SuccessfulSaleTests style).
        var (itemId, warehouseId) = await MessagingTestSupport.SeedSaleContextAsync(
            _factory, _client, stock: 10, "TEST-PUB");
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");

        // Act: a real order through the broker-mode app, then the journal cycle.
        var orderResponse = await _client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 3 } },
        });
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);
        var orderId = (await orderResponse.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("id").GetInt32();

        // The test client has no drain shim: run the journal cycle explicitly.
        await MessagingTestSupport.DrainOutboxAsync(_factory);

        // Assert: the capture bus saw the fact, carrying the journal's envelope id.
        await MessagingTestSupport.WaitUntilAsync(
            () => Task.FromResult(_captured.Any(c => c.OrderId == orderId)),
            TimeSpan.FromSeconds(30),
            $"OrderSubmittedIntegrationEvent for order {orderId} should reach the capture queue.");

        var captured = _captured.Single(c => c.OrderId == orderId);

        var journaled = (await MessagingTestSupport
            .LoadJournaledContractsAsync<OrderSubmittedIntegrationEvent>(_factory))
            .Single(c => c.OrderId == orderId);

        Assert.Equal(journaled.MessageId, captured.MessageId);
        Assert.Equal(warehouseId, captured.WarehouseId);
        // MT routes through the fanout type exchange: the routing key is empty.
        Assert.True(string.IsNullOrEmpty(captured.RoutingKey),
            $"Expected the fanout convention (empty routing key), got '{captured.RoutingKey}'.");
    }

    [Fact]
    public async Task InsufficientStock_RollsBack_AndPublishesNothing()
    {
        var capturedBefore = _captured.Count;
        var journaledBefore = await MessagingTestSupport.CountJournaledAsync(
            _factory, typeof(OrderSubmittedIntegrationEvent));

        // 2 units on stock, order 5: the in-transaction stock handler throws
        // InsufficientStockException → the Sales transaction rolls back (409) →
        // nothing is journaled, so nothing can reach the broker.
        var (itemId, warehouseId) = await MessagingTestSupport.SeedSaleContextAsync(
            _factory, _client, stock: 2, "TEST-PUB-ROLLBACK");
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderResponse = await _client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 5 } },
        });
        Assert.Equal(HttpStatusCode.Conflict, orderResponse.StatusCode);

        await MessagingTestSupport.DrainOutboxAsync(_factory);

        // Negative assertion: "nothing arrived" has no observable signal, so
        // give the broker a short settle window and require both counters to
        // stand still (the rolled-back order never reached the journal).
        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(capturedBefore, _captured.Count);
        Assert.Equal(journaledBefore, await MessagingTestSupport.CountJournaledAsync(
            _factory, typeof(OrderSubmittedIntegrationEvent)));
    }

    [Fact]
    public async Task InProcessMode_JournalsTheFact_ButNeverReachesTheBroker()
    {
        // Decision D1: the journal fills in every mode; only the delivery side
        // branches. The base fixture runs InProcess (bus off) — its order must
        // journal (bridge delivery) without touching the broker.
        var capturedBefore = _captured.Count;
        var journaledBefore = await MessagingTestSupport.CountJournaledAsync(
            _factory, typeof(OrderSubmittedIntegrationEvent));

        var token = await _fixture.LoginAsManagerAsync();
        _fixture.Client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        var (itemId, warehouseId) = await MessagingTestSupport.SeedSaleContextAsync(
            _fixture.Factory, _fixture.Client, stock: 10, "TEST-PUB-INPROC");
        var customerId = await _fixture.CreateCustomerAsync($"Покупець {Guid.NewGuid():N}");
        var orderResponse = await _fixture.Client.PostAsJsonAsync("/api/orders", new
        {
            warehouseId,
            customerId,
            redeemPoints = 0,
            items = new[] { new { itemId, quantity = 1 } },
        });
        Assert.Equal(HttpStatusCode.Created, orderResponse.StatusCode);

        // The base client already drains after every write; one explicit cycle
        // keeps the intent obvious.
        await _fixture.DrainOutboxAsync();

        await Task.Delay(TimeSpan.FromSeconds(2));
        Assert.Equal(capturedBefore, _captured.Count);
        // The fact was journaled — InProcess delivery is the MediatR bridge only.
        Assert.Equal(journaledBefore + 1, await MessagingTestSupport.CountJournaledAsync(
            _factory, typeof(OrderSubmittedIntegrationEvent)));
    }
}

/// <summary>What the capture bus received: envelope id, payload identity and routing.</summary>
internal sealed record CapturedOrderSubmitted(
    Guid MessageId, int OrderId, int WarehouseId, string? RoutingKey);

/// <summary>
/// Capture consumer for OrderSubmittedIntegrationEvent — the order fact with
/// no production consumer, so this queue is the publish test's observation
/// point. It records and acks; no business logic.
/// </summary>
internal sealed class OrderSubmittedCaptureConsumer(ConcurrentBag<CapturedOrderSubmitted> sink)
    : IConsumer<OrderSubmittedIntegrationEvent>
{
    public Task Consume(ConsumeContext<OrderSubmittedIntegrationEvent> context)
    {
        sink.Add(new CapturedOrderSubmitted(
            context.Message.MessageId,
            context.Message.OrderId,
            context.Message.WarehouseId,
            // RoutingKey is a RoutingKeyExtensions method on ConsumeContext
            // (the fanout type-exchange delivery carries an empty key).
            context.RoutingKey()));
        return Task.CompletedTask;
    }
}
