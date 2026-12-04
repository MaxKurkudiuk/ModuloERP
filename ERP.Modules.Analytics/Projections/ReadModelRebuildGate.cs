namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Serializes read-model rebuilds (Stage 22, Step 6). A rebuild deletes and
/// repopulates whole projections, so two concurrent rebuilds (or a rebuild
/// racing the startup backfill) would interleave their deletes. Registered as
/// a singleton; the rebuild endpoint refuses a second run with 409 instead of
/// queueing it behind a slow full rebuild.
/// </summary>
public sealed class ReadModelRebuildGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    /// <summary>Enters the gate without waiting; <c>false</c> means a rebuild is running.</summary>
    public bool TryEnter() => _semaphore.Wait(0);

    public void Exit() => _semaphore.Release();

    public void Dispose() => _semaphore.Dispose();
}
