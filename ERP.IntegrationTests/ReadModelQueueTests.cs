using ERP.Modules.Analytics.Entities;
using ERP.Modules.Analytics.Options;
using ERP.Modules.Analytics.Projections;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ERP.IntegrationTests;

// Stage 22, Step 4: the projection queue is in-process and has no database
// dependency, so it is exercised directly instead of through the HTTP host
// (and without the shared container). Since Stage 31 Крок 3 the jobs carry
// the normalized projection payload (ProjectionData) instead of a source
// key - the worker projects without touching any source schema.
public class ReadModelQueueTests
{
    [Fact]
    public async Task TryEnqueue_WhenQueueIsFull_ReturnsFalseAndKeepsPendingCount()
    {
        var queue = CreateQueue(capacity: 2);

        Assert.True(queue.TryEnqueue(ItemJob(1)));
        Assert.True(queue.TryEnqueue(ItemJob(2)));
        Assert.Equal(2, queue.PendingCount);

        // Full: the job is refused (never blocks) instead of being silently
        // dropped by BoundedChannelFullMode.DropWrite, which still returns true.
        Assert.False(queue.TryEnqueue(ItemJob(3)));
        Assert.Equal(2, queue.PendingCount);

        var first = await queue.ReadAsync(CancellationToken.None);
        Assert.Equal(ItemJob(1), first);

        // Draining one job makes room for the next one.
        Assert.True(queue.TryEnqueue(ItemJob(3)));
        Assert.Equal(2, queue.PendingCount);
    }

    [Fact]
    public async Task TryEnqueue_PreservesFifoOrder()
    {
        var queue = CreateQueue(capacity: 4);

        queue.TryEnqueue(ItemJob(1));
        queue.TryEnqueue(new ProjectWarehouseJob(Warehouse(2)));
        queue.TryEnqueue(MovementJob(3));

        Assert.Equal(ItemJob(1), await queue.ReadAsync(CancellationToken.None));
        Assert.Equal(new ProjectWarehouseJob(Warehouse(2)), await queue.ReadAsync(CancellationToken.None));
        Assert.Equal(MovementJob(3), await queue.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public void Constructor_WithNonPositiveCapacity_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => CreateQueue(capacity: 0));
        Assert.Throws<InvalidOperationException>(() => CreateQueue(capacity: -5));
    }

    private static ReadModelQueue CreateQueue(int capacity) =>
        new(
            Options.Create(new AnalyticsOptions { QueueCapacity = capacity }),
            new ThrowingScopeFactory(),
            NullLogger<ReadModelQueue>.Instance);

    // Record equality: identically built payload records compare equal, so
    // the dequeue assertions pin both the order and the carried payload.
    private static ProjectItemJob ItemJob(int id) =>
        new(new ItemProjectionData(id, $"SKU-Q-{id}", $"Товар {id}", id * 10m));

    private static WarehouseProjectionData Warehouse(int id) =>
        new(id, $"WH-Q-{id}", "Тест", Deleted: false);

    private static ProjectMovementJob MovementJob(int id) =>
        new(new MovementProjectionData(
            id,
            StockMovementType.Inbound,
            id,
            "Тест",
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            id,
            id,
            null,
            null));

    /// <summary>
    /// The degraded mark runs in a fresh scope and swallows its own failures,
    /// so a scope factory that cannot resolve anything proves the queue never
    /// throws (and never blocks the caller) when it overflows.
    /// </summary>
    private sealed class ThrowingScopeFactory : IServiceScopeFactory
    {
        public IServiceScope CreateScope()
            => throw new InvalidOperationException("No DI scope in this test.");
    }
}