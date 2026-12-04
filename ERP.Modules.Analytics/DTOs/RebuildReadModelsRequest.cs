namespace ERP.Modules.Analytics.DTOs;

/// <summary>
/// Body of <c>POST /api/analytics/read-models/rebuild</c> (Stage 22, Step 6).
/// <c>null</c> or an empty list rebuilds every projection in dependency order.
/// </summary>
public class RebuildReadModelsRequest
{
    /// <summary>
    /// Projection names from <c>ProjectionNames</c> (case-insensitive). Unknown
    /// names are rejected with 400.
    /// </summary>
    public IReadOnlyList<string>? Projections { get; set; }
}
