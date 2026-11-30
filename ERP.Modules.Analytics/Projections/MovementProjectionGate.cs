namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Serializes the stock-movement journal drain (Stage 22). Both the projection
/// queue worker (<c>ProjectMovementsJob</c>) and the safety-net sweep call
/// <see cref="IReadModelProjector.ProjectPendingMovementsAsync"/>. Without a
/// gate they can read the same <c>ProjectionCheckpoint.LastSourceId</c> and race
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
