using ERP.Contracts.Common;
using ERP.Contracts.Core;
using ERP.Core.Messaging;
using ERP.Core.Services;

namespace ERP.IntegrationTests;

// Stage 31 Крок 6 (architect review M-1(b)): EventPublisher stamps the
// ambient CorrelationContext onto integration-event envelopes at the publish
// boundary — unit level, no broker/DB: a recording IOutbox captures the
// (type, payload) pairs instead of journalling. The AsyncLocal is owned per
// test (set + finally reset) so no ambient id leaks into neighbouring
// tests; the class stays outside the "integration" collection because it
// needs no fixture.
public class EventPublisherCorrelationTests
{
    [Fact]
    public async Task PublishAsync_StampsAmbientCorrelationId_WhenUnsetOnMessage()
    {
        var outbox = new RecordingOutbox();
        var publisher = new EventPublisher(outbox);

        CorrelationContext.CurrentCorrelationId = "corr-1";
        try
        {
            await publisher.PublishAsync(NewItemChanged());
        }
        finally
        {
            CorrelationContext.CurrentCorrelationId = null;
        }

        var entry = Assert.Single(outbox.Enqueued);
        Assert.Equal(typeof(ItemChangedIntegrationEvent).FullName, entry.Type);
        Assert.Equal("corr-1", ((IntegrationEvent)entry.Payload).CorrelationId);
    }

    [Fact]
    public async Task PublishAsync_ExplicitCorrelationId_WinsOverAmbient()
    {
        // An explicitly set call-site value always wins over the ambient id.
        var outbox = new RecordingOutbox();
        var publisher = new EventPublisher(outbox);

        var message = NewItemChanged();
        message.CorrelationId = "explicit-wins";

        CorrelationContext.CurrentCorrelationId = "corr-1";
        try
        {
            await publisher.PublishAsync(message);
        }
        finally
        {
            CorrelationContext.CurrentCorrelationId = null;
        }

        var entry = Assert.Single(outbox.Enqueued);
        Assert.Equal("explicit-wins", ((IntegrationEvent)entry.Payload).CorrelationId);
    }

    [Fact]
    public async Task PublishAsync_WithoutAmbientContext_LeavesCorrelationIdUntouched()
    {
        // Background flows (no HTTP context) publish untouched: the
        // envelope's CorrelationId stays null.
        var outbox = new RecordingOutbox();
        var publisher = new EventPublisher(outbox);

        CorrelationContext.CurrentCorrelationId = null;
        try
        {
            await publisher.PublishAsync(NewItemChanged());
        }
        finally
        {
            CorrelationContext.CurrentCorrelationId = null;
        }

        var entry = Assert.Single(outbox.Enqueued);
        Assert.Equal(typeof(ItemChangedIntegrationEvent).FullName, entry.Type);
        Assert.Null(((IntegrationEvent)entry.Payload).CorrelationId);
    }

    private static ItemChangedIntegrationEvent NewItemChanged() => new()
    {
        ItemId = 1,
        Code = "SKU-CORR-UNIT",
        Name = "Тестовий товар",
        BasePrice = 1m,
    };

    /// <summary>Records (type, payload) pairs instead of journalling.</summary>
    private sealed class RecordingOutbox : IOutbox
    {
        public List<(string Type, object Payload)> Enqueued { get; } = [];

        public Task EnqueueAsync(string type, object payload, CancellationToken ct = default)
        {
            Enqueued.Add((type, payload));
            return Task.CompletedTask;
        }
    }
}
