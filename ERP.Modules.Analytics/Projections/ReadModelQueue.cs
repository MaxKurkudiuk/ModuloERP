using ERP.Modules.Analytics.Data;
using ERP.Modules.Analytics.Options;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Threading.Channels;

namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Bounded in-process queue of <see cref="ReadModelJob"/> (Stage 22, Step 4).
/// <para>
/// Jobs are enqueued from the request thread and consumed by the projection
/// worker. The queue is bounded by <c>Analytics:QueueCapacity</c>; when it is
/// full, <see cref="TryEnqueue"/> refuses the job without blocking, the owning
/// projection is marked degraded, and the HTTP request keeps its normal latency.
/// </para>
/// </summary>
public sealed class ReadModelQueue : IReadModelQueue
{
    private readonly Channel<ReadModelJob> _channel;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ReadModelQueue> _logger;

    public ReadModelQueue(
        IOptions<AnalyticsOptions> options,
        IServiceScopeFactory scopeFactory,
        ILogger<ReadModelQueue> logger)
    {
        // Bounded by Analytics:QueueCapacity; a non-positive capacity is a
        // configuration error and fails fast at startup. When the queue is full
        // the write is dropped (never blocked) and the projection is marked
        // degraded.
        var capacity = options.Value.QueueCapacity;
        if (capacity <= 0)
        {
            throw new InvalidOperationException(
                $"Analytics:QueueCapacity must be positive, but was {capacity}.");
        }

        _channel = Channel.CreateBounded<ReadModelJob>(new BoundedChannelOptions(capacity)
        {
            // Wait + TryWrite gives a non-blocking enqueue *and* an honest false
            // when the queue is full. BoundedChannelFullMode.DropWrite drops the
            // item but still returns true from TryWrite, so an overflow could
            // never be detected (and the checkpoint never marked degraded).
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    /// <summary>
    /// Tries to enqueue a job. Returns <c>true</c> when the job was accepted and
    /// <c>false</c> when the queue is full and the job was dropped (the
    /// projection is then marked degraded). Never blocks the caller.
    /// </summary>
    public bool TryEnqueue(ReadModelJob job)
    {
        if (_channel.Writer.TryWrite(job))
        {
            return true;
        }

        _logger.LogWarning(
            "Projection queue is full; dropping job for projection '{Projection}' and marking it degraded.",
            job.ProjectionName);

        // The queue is a singleton but AnalyticsDbContext is scoped, so the
        // degraded mark runs in a fresh scope. It is fire-and-forget so the
        // HTTP request is never blocked by the DB write; failures are logged,
        // never thrown.
        _ = MarkDegradedAsync(job.ProjectionName);

        return false;
    }

    /// <summary>Number of jobs currently waiting to be projected.</summary>
    public int PendingCount => _channel.Reader.Count;

    /// <summary>
    /// Waits for and returns the next job. The worker is the single consumer
    /// of the queue (the underlying channel is created with
    /// <c>SingleReader = true</c>); throws <see cref="OperationCanceledException"/>
    /// when the token is cancelled.
    /// </summary>
    public ValueTask<ReadModelJob> ReadAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);

    private async Task MarkDegradedAsync(string projectionName)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AnalyticsDbContext>();
            var checkpoint = await db.ProjectionCheckpoints
                .FirstOrDefaultAsync(c => c.Name == projectionName);

            if (checkpoint is null)
            {
                _logger.LogWarning(
                    "No checkpoint found for projection '{Projection}'; cannot mark it degraded.",
                    projectionName);
                return;
            }

            checkpoint.LastError =
                $"Queue full: job dropped for projection '{projectionName}' at {DateTime.UtcNow:O}";
            checkpoint.UpdatedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to mark projection '{Projection}' as degraded.", projectionName);
        }
    }
}
