namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Serializes upserts of the movements read model (Stage 22; re-scoped by
/// Stage 31 Крок 3). Every path that writes a movement fact — the live
/// handlers/consumers, the projection queue worker, the journal rebuild and
/// the safety-net sweep — goes through
/// <see cref="IReadModelProjector.ProjectMovementAsync"/>. Without a gate they
/// can pick the same <c>MovementId</c> as "new" at the same moment and race
/// on the <c>StockMovementReadModels.MovementId</c> primary key, producing
/// spurious failures. Registered as a singleton.
/// </summary>
public sealed class MovementProjectionGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public Task WaitAsync(CancellationToken cancellationToken = default)
        => _semaphore.WaitAsync(cancellationToken);

    public void Release() => _semaphore.Release();

    public void Dispose() => _semaphore.Dispose();
}
