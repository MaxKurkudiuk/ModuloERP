namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Result of <c>POST /api/analytics/read-models/reconcile</c> (Stage 22,
/// Step 6). Every projection is compared against its source; missing or stale
/// keys are repaired through the projectors. Source ledgers are never written.
/// <see cref="Missing"/> counts keys that needed repair (absent or stale) and
/// <see cref="Repaired"/> counts the ones the run fixed successfully.
/// </summary>
public class ReadModelReconciliationDto
{
    public DateTime CheckedAt { get; set; }

    public int SourceCount { get; set; }
    public int ReadModelCount { get; set; }
    public int Missing { get; set; }
    public int Repaired { get; set; }
    public IReadOnlyList<string> Errors { get; set; } = Array.Empty<string>();

    public IReadOnlyList<ReadModelReconciliationItemDto> Projections { get; set; }
        = Array.Empty<ReadModelReconciliationItemDto>();
}

public class ReadModelReconciliationItemDto
{
    public string Name { get; set; } = string.Empty;

    public int SourceCount { get; set; }
    public int ReadModelCount { get; set; }

    /// <summary>Sum of the projection's value column (stock quantity, order total, ...).</summary>
    public decimal SourceSum { get; set; }
    public decimal ReadModelSum { get; set; }

    public int Missing { get; set; }
    public int Repaired { get; set; }

    public int? MaxSourceId { get; set; }
    public int? MaxReadModelId { get; set; }

    public string? Error { get; set; }
}
