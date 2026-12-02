namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Result of <c>POST /api/analytics/read-models/rebuild</c> (Stage 22, Step 6):
/// which projections were rebuilt and how many rows each one holds afterwards.
/// </summary>
public class ReadModelRebuildDto
{
    public DateTime StartedAt { get; set; }
    public DateTime CompletedAt { get; set; }
    public IReadOnlyList<ReadModelRebuildItemDto> Projections { get; set; }
        = Array.Empty<ReadModelRebuildItemDto>();
}

public class ReadModelRebuildItemDto
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Rows written by this rebuild.</summary>
    public int Rows { get; set; }

    /// <summary>Source rows the projection now mirrors.</summary>
    public int SourceCount { get; set; }
}
