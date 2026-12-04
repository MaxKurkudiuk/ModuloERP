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
