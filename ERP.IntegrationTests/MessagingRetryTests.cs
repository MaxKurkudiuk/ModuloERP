using System.Collections.Concurrent;
using ERP.Messaging.Admin;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ERP.IntegrationTests;

/// <summary>
/// Stage 30 Крок 7: retry exhaustion → dead-letter queue → recovery through
/// the Крок 7 admin service layer. Runs against a real broker (Testcontainers
/// RabbitMQ) with a dedicated standalone bus: the production consumers
/// swallow errors by design (Крок 5's ack-after-log policy), so a dedicated
/// flaky consumer is the only deterministic fault source. The retry wiring
/// mirrors production (IRetryConfigurator.Intervals, fast test schedule);
/// the error queue is MassTransit's default {queue}_error — declared lazily
/// by the broker on the first dead-letter, so the waits below poll the
/// Management API for its existence before the first AMQP peek.
/// </summary>
[Collection("integration")]
public class MessagingRetryTests : IAsyncLifetime
{
    private const string QueuePrefix = "retry-tests";
    private const string PoisonQueue = QueuePrefix + "-flaky";
    private const string ErrorQueue = PoisonQueue + "_error";

    private readonly TestFixture _fixture;

    private ServiceProvider _provider = null!;
    private IBusControl _bus = null!;
    private FlakyConsumerState _state = null!;
    private MessagingAdminService _admin = null!;

    public MessagingRetryTests(TestFixture fixture) => _fixture = fixture;

    public async Task InitializeAsync()
    {
        _state = new FlakyConsumerState();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_state);
        services.AddMassTransit(x =>
        {
            x.SetEndpointNameFormatter(new KebabCaseEndpointNameFormatter(QueuePrefix));
            x.AddConsumer<FlakyConsumer>();
            x.UsingRabbitMq((context, cfg) =>
            {
                cfg.Host(_fixture.RabbitMqHost, (ushort)_fixture.RabbitMqAmqpPort, "/", h =>
                {
                    h.Username(TestFixture.RabbitMqTestUsername);
                    h.Password(TestFixture.RabbitMqTestPassword);
                });

                // Fast schedule: 3 retries at 50 ms (the production default —
                // 8 retries over ~31 s — would make the suite crawl).
                cfg.UseMessageRetry(r => r.Intervals(50, 50, 50));
                cfg.ConfigureEndpoints(context);
            });
        });

        _provider = services.BuildServiceProvider();
        _bus = _provider.GetRequiredService<IBusControl>();
        await _bus.StartAsync();

        _admin = MessagingTestSupport.CreateAdminService(
            _fixture.RabbitMqHost, _fixture.RabbitMqAmqpPort, _fixture.RabbitMqManagementPort);
    }

    public async Task DisposeAsync()
    {
        await _bus.StopAsync();
        await _provider.DisposeAsync();
    }

    [Fact]
    public async Task PoisonedMessage_ExhaustsRetries_And_LandsInErrorQueue()
    {
        _state.ShouldFail = true;

        var first = new PoisonTestMessage { Payload = "poison-1" };
        var second = new PoisonTestMessage { Payload = "poison-2" };
        await _bus.Publish(first);
        await _bus.Publish(second);

        await WaitForDlqHandleAsync(first.MessageId, second.MessageId);

        var final = await _admin.GetDlqMessagesAsync(ErrorQueue, CancellationToken.None);
        Assert.Contains(final, m => m.MessageId == first.MessageId && m.Queue == ErrorQueue);
        Assert.Contains(final, m => m.MessageId == second.MessageId && m.Queue == ErrorQueue);

        // The consumer never succeeded while failing.
        Assert.DoesNotContain("poison-1", _state.Processed);
        Assert.DoesNotContain("poison-2", _state.Processed);
    }

    [Fact]
    public async Task ReplayFromDlq_RestoresProcessingState()
    {
        _state.ShouldFail = true;
        var message = new PoisonTestMessage { Payload = "replay-me" };
        await _bus.Publish(message);

        await WaitForDlqHandleAsync(message.MessageId);

        // The fix lands: the consumer succeeds from now on.
        _state.ShouldFail = false;

        var replayed = await _admin.ReplayAsync(message.MessageId, CancellationToken.None);
        Assert.True(replayed, "Replay should find the message in the error queue.");

        await MessagingTestSupport.WaitUntilAsync(
            () => Task.FromResult(_state.Processed.Contains("replay-me")),
            TimeSpan.FromSeconds(15),
            "The replayed message should be re-consumed and processed.");

        // The message left the DLQ (re-published to the consumer queue, then consumed).
        var dlq = await _admin.GetDlqMessagesAsync(ErrorQueue, CancellationToken.None);
        Assert.DoesNotContain(dlq, m => m.MessageId == message.MessageId);
    }

    [Fact]
    public async Task DiscardFromDlq_RemovesTheMessage()
    {
        _state.ShouldFail = true;
        var message = new PoisonTestMessage { Payload = "discard-me" };
        await _bus.Publish(message);

        await WaitForDlqHandleAsync(message.MessageId);

        var discarded = await _admin.DiscardAsync(message.MessageId, CancellationToken.None);
        Assert.True(discarded, "Discard should find the message in the error queue.");

        // Second discard: the message is gone (the endpoint's 404 case).
        var again = await _admin.DiscardAsync(message.MessageId, CancellationToken.None);
        Assert.False(again, "A second discard should not find the removed message.");

        await MessagingTestSupport.WaitUntilAsync(
            async () => !(await _admin.GetDlqMessagesAsync(ErrorQueue, CancellationToken.None))
                .Any(m => m.MessageId == message.MessageId),
            TimeSpan.FromSeconds(10),
            "The discarded message should be gone from the error queue.");

        // Discard never re-publishes: nothing was re-processed.
        Assert.DoesNotContain("discard-me", _state.Processed);
    }

    /// <summary>
    /// Waits until the lazily-declared _error queue exists (Management API —
    /// basic.get on a missing queue faults the channel) and the given
    /// envelope handles are visible in it.
    /// </summary>
    private async Task WaitForDlqHandleAsync(params Guid[] handles)
    {
        await MessagingTestSupport.WaitUntilAsync(
            async () =>
            {
                var queues = await _admin.GetQueuesAsync(CancellationToken.None);
                if (!queues.Any(q => q.Name == ErrorQueue))
                    return false;

                var dlq = await _admin.GetDlqMessagesAsync(ErrorQueue, CancellationToken.None);
                return handles.All(h => dlq.Any(m => m.MessageId == h));
            },
            TimeSpan.FromSeconds(30),
            $"The poisoned message(s) should reach the '{ErrorQueue}' queue after retry exhaustion.");
    }
}

/// <summary>
/// Test message for the retry/DLQ suite; carries its own MessageId (like
/// IntegrationEvent) so the admin service resolves the DLQ handle from the
/// JSON body.
/// </summary>
internal sealed class PoisonTestMessage
{
    public Guid MessageId { get; init; } = Guid.NewGuid();
    public string Payload { get; init; } = string.Empty;
}

/// <summary>
/// Fault-injectable consumer: throws while <see cref="FlakyConsumerState.ShouldFail"/>,
/// records payloads once fixed. The production consumers swallow errors by
/// design (Крок 5), so this dedicated consumer is the deterministic fault
/// source for the retry/DLQ suite.
/// </summary>
internal sealed class FlakyConsumer(FlakyConsumerState state) : IConsumer<PoisonTestMessage>
{
    public Task Consume(ConsumeContext<PoisonTestMessage> context)
    {
        if (state.ShouldFail)
            throw new InvalidOperationException("Poison pill for the Крок 7 retry test.");

        state.Processed.Add(context.Message.Payload);
        return Task.CompletedTask;
    }
}

internal sealed class FlakyConsumerState
{
    public volatile bool ShouldFail;
    public ConcurrentBag<string> Processed { get; } = new();
}
