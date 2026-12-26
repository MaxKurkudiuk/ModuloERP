namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Result of <c>POST /api/analytics/read-models/reconcile</c> (Stage 22,
/// Step 6). Since Stage 31 Крок 3 every projection is compared against the
/// Stage 23 integration event journal (read through
/// <c>IIntegrationEventJournal</c>), not a source schema: the latest fact per
/// natural key is the expected state, and missing or stale read rows are
/// repaired through the projectors. Source ledgers are never written.
/// <see cref="Missing"/> counts keys that needed repair (absent or stale) and
/// <see cref="Repaired"/> counts the ones the run fixed successfully.
/// </summary>
public class ReadModelReconciliationDto
{
    public DateTime CheckedAt { get; set; }

    /// <summary>Journal rows scanned across all projections.</summary>
    public int JournalCount { get; set; }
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

    /// <summary>Journal rows of the projection's event types that were scanned.</summary>
    public int JournalCount { get; set; }
    public int ReadModelCount { get; set; }

    /// <summary>
    /// Sum of the latest journal fact per key (stock quantity, order total,
    /// item base price, ...) — the value the read model is expected to add up
    /// to over the keys the journal can verify. Read rows whose key has no
    /// journal fact (unverifiable, left alone by the reconcile) are not
    /// included, so a surplus there keeps the sums apart by design.
    /// </summary>
    public decimal JournalSum { get; set; }
    public decimal ReadModelSum { get; set; }

    public int Missing { get; set; }
    public int Repaired { get; set; }

    /// <summary>Horizon of the scanned journal (newest OccurredAt).</summary>
    public DateTime? MaxJournalOccurredAt { get; set; }

    /// <summary>Highest natural key held by the read model.</summary>
    public int? MaxReadModelId { get; set; }

    public string? Error { get; set; }
}
