namespace ERP.Modules.Analytics.Projections;

/// <summary>
/// Unit of work for the read-model projection pipeline (Stage 22, Step 4).
/// Each job refreshes exactly one projection; <see cref="ProjectionName"/>
/// identifies which checkpoint owns the job, so the queue can mark that
/// projection as degraded when the job is dropped.
/// </summary>
public abstract record ReadModelJob
{
    /// <summary>The projection this job updates (one of <see cref="ProjectionNames"/>).</summary>
    public abstract string ProjectionName { get; }
}
