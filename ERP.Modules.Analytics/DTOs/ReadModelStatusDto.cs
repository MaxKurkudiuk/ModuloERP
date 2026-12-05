namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Diagnostics for the read side (Stage 22): one row per projection so the
/// dashboard can show how far behind each read model is and whether the last
/// projection attempt failed.
/// </summary>
public class ReadModelStatusDto
{
    public DateTime CheckedAt { get; set; }
    public IReadOnlyList<ProjectionStatusDto> Projections { get; set; } = Array.Empty<ProjectionStatusDto>();

    /// <summary>
    /// Backlog of the transactional outbox (Stage 23): the source events that
    /// feed these projections. A growing queue here explains a lagging read model.
    /// </summary>
    public OutboxBacklogDto Outbox { get; set; } = new();
}

/// <summary>
/// Pending/failed <c>core."OutboxMessages"</c> rows. A row counts as failed once
/// it exhausted <c>MaxRetries</c> and needs an Admin retry.
/// </summary>
public class OutboxBacklogDto
{
    /// <summary>Rows waiting for their first successful publish.</summary>
    public int Pending { get; set; }

    /// <summary>Rows that reached the retry limit and are no longer polled.</summary>
    public int Failed { get; set; }

    /// <summary>Last successful publish, <c>null</c> when nothing was published yet.</summary>
    public DateTime? LastProcessedAt { get; set; }
}

public class ProjectionStatusDto
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Rows currently held by the read model.</summary>
    public int Count { get; set; }

    /// <summary>True once a rebuild/backfill has populated the projection.</summary>
    public bool IsInitialized { get; set; }

    /// <summary>Initialized and no unacknowledged projection error.</summary>
    public bool IsHealthy { get; set; }

    public DateTime? LastSuccessAt { get; set; }
    public string? LastError { get; set; }

    /// <summary>
    /// Unprojected source movements for the <c>StockMovements</c> projection
    /// (max source id minus the checkpoint); <c>null</c> for the others, which
    /// are keyed by full-row upserts rather than a journal.
    /// </summary>
    public int? Lag { get; set; }
}
