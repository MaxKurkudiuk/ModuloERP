using ERP.Contracts.Core;
using ERP.Contracts.Sales;
using ERP.Core.Events;
using ERP.Core.Messaging;
using ERP.Messaging.Dispatchers;
using MassTransit;
using MassTransit.Testing;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.IntegrationTests;

// Probe consumers and the recording handler are top-level on purpose: MT
// endpoint naming and MediatR's assembly scan both work most predictably
// with non-nested types. They carry no side effects — the assertions are on
// receipt, not on business state.
internal sealed class ItemChangedProbeConsumer : IConsumer<ItemChangedIntegrationEvent>
{
    public Task Consume(ConsumeContext<ItemChangedIntegrationEvent> context) => Task.CompletedTask;
}

internal sealed class OrderSubmittedProbeConsumer : IConsumer<OrderSubmittedIntegrationEvent>
{
    public Task Consume(ConsumeContext<OrderSubmittedIntegrationEvent> context) => Task.CompletedTask;
}

internal sealed class NotificationRecorder
{
    public List<INotification> Received { get; } = [];
}

internal sealed class RecordingItemChangedHandler(NotificationRecorder recorder)
    : INotificationHandler<ItemChangedEvent>
{
    public Task Handle(ItemChangedEvent notification, CancellationToken cancellationToken)
    {
        lock (recorder.Received)
        {
            recorder.Received.Add(notification);
        }

        return Task.CompletedTask;
    }
}

/// <summary>
/// Stage 30 Крок 6: the dispatch matrix for contract journal rows.
/// InProcess (the fixture host default) keeps the Core bridge — every
/// side-effect assertion in the suite already exercises it, and here the
/// registration itself is pinned. Broker/Dual run against the in-memory
/// MassTransit harness (the Крок 5 pattern): the broker half must reach a
/// consumer, and Dual must run both halves while a bus-only fact reaches
/// only the bus.
/// </summary>
[Collection("integration")]
public class ContractDispatcherTests(TestFixture fixture)
{
    private readonly TestFixture _fixture = fixture;

    private static ItemChangedIntegrationEvent NewItemChanged() => new()
    {
        ItemId = 42,
        Code = "SKU-DISPATCH",
        Name = "Тест",
        BasePrice = 10m,
        ChangeType = ERP.Contracts.Core.ItemChangeType.Created,
    };

    private static OrderSubmittedIntegrationEvent NewOrderSubmitted() => new()
    {
        OrderId = 7,
        WarehouseId = 3,
        Items = [new OrderLineSnapshot { ItemId = 1, Quantity = 2 }],
    };

    [Fact]
    public void FixtureHost_InProcessMode_ResolvesBridgeDispatcher()
    {
        // The shared fixture host runs Messaging:Mode=InProcess (the
        // appsettings default, RabbitMq:Enabled notwithstanding) — contract
        // rows must dispatch through the Core bridge, which is what every
        // side-effect assertion in the suite relies on.
        using var scope = _fixture.Factory.Services.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<IOutboxContractDispatcher>();

        Assert.IsType<BridgeOutboxContractDispatcher>(dispatcher);
    }

    [Fact]
    public async Task BrokerMode_ContractRow_ReachesTheBus()
    {
        // No MediatR in this container at all: if the broker dispatcher ever
        // grew an in-process half, resolution would fail and the test would
        // not pass — bus-only delivery is structural here.
        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddScoped<BusOutboxContractDispatcher>();
                s.AddScoped<IOutboxContractDispatcher>(
                    sp => sp.GetRequiredService<BusOutboxContractDispatcher>());
            },
            x => x.AddConsumer<ItemChangedProbeConsumer>());

        var dispatcher = provider.GetRequiredService<IOutboxContractDispatcher>();
        await dispatcher.DispatchAsync(NewItemChanged());

        var harness = provider.GetRequiredService<ITestHarness>();
        Assert.True(await harness.Consumed.Any<ItemChangedIntegrationEvent>());
    }

    [Fact]
    public async Task DualMode_RunsBothHalves_BusOnlyFactReachesOnlyTheBus()
    {
        await using var provider = await ConsumerHarnessSupport.StartAsync(
            s =>
            {
                s.AddSingleton<IIntegrationEventBridge, IntegrationEventBridge>();
                s.AddSingleton<NotificationRecorder>();
                s.AddMediatR(cfg =>
                    cfg.RegisterServicesFromAssembly(typeof(NotificationRecorder).Assembly));
                s.AddScoped<BridgeOutboxContractDispatcher>();
                s.AddScoped<DualOutboxContractDispatcher>();
                s.AddScoped<IOutboxContractDispatcher>(
                    sp => sp.GetRequiredService<DualOutboxContractDispatcher>());
            },
            x =>
            {
                x.AddConsumer<ItemChangedProbeConsumer>();
                x.AddConsumer<OrderSubmittedProbeConsumer>();
            });

        var dispatcher = provider.GetRequiredService<IOutboxContractDispatcher>();
        var recorder = provider.GetRequiredService<NotificationRecorder>();
        var harness = provider.GetRequiredService<ITestHarness>();

        // Mapped contract: the bridge half runs (recorder) and the bus half
        // delivers (probe consumer).
        var itemChanged = NewItemChanged();
        await dispatcher.DispatchAsync(itemChanged);

        Assert.True(await harness.Consumed.Any<ItemChangedIntegrationEvent>());
        Assert.Contains(
            recorder.Received,
            n => n is ItemChangedEvent e && e.ItemId == itemChanged.ItemId);

        // Bus-only fact (decision D3): the bridge maps it to null, so only
        // the bus half runs — the recorder stays untouched.
        await dispatcher.DispatchAsync(NewOrderSubmitted());

        Assert.True(await harness.Consumed.Any<OrderSubmittedIntegrationEvent>());
        Assert.Single(recorder.Received);
    }
}
