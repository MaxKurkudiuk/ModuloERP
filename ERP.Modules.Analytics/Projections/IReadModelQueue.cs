namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Bounded in-process queue of <see cref="ReadModelJob"/> (Stage 22, Step 4).
/// Jobs are enqueued from the request thread and consumed by the projection
/// worker; the queue must never block an HTTP request.
/// </summary>
public interface IReadModelQueue
{
    /// <summary>
    /// Tries to enqueue a job. Returns <c>true</c> if the job was accepted,
    /// <c>false</c> if the queue is full and the job was dropped (the
    /// projection is marked as degraded). Never blocks the caller.
    /// </summary>
    bool TryEnqueue(ReadModelJob job);

    /// <summary>Number of jobs currently waiting to be projected.</summary>
    int PendingCount { get; }
}
