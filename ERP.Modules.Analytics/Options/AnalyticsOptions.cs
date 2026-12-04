namespace ERP.Modules.Analytics.Options;

/// <summary>
/// Stage 22 read-model projection settings (appsettings section <c>Analytics</c>).
/// <para>
/// <see cref="ProjectionMode"/> is <c>Background</c> in production and <c>Inline</c>
/// in integration tests, so a GET that follows a POST sees the projection.
/// </para>
/// </summary>
public sealed class AnalyticsOptions
{
    public const string SectionName = "Analytics";

    public const string BackgroundMode = "Background";
    public const string InlineMode = "Inline";

    /// <summary>Background queue + hosted worker, or inline projection on the request path.</summary>
    public string ProjectionMode { get; set; } = BackgroundMode;

    /// <summary>Bounded capacity of the in-process projection queue.</summary>
    public int QueueCapacity { get; set; } = 10_000;

    /// <summary>Safety-net poll interval for the stock-movement journal; &lt;= 0 disables it.</summary>
    public int MovementPollSeconds { get; set; } = 30;

    /// <summary>Batch size used by rebuild/backfill.</summary>
    public int RebuildBatchSize { get; set; } = 500;

    /// <summary>Rebuild every uninitialized projection at startup (large databases: keep false).</summary>
    public bool AutoBackfill { get; set; }

    public bool IsInline => string.Equals(ProjectionMode, InlineMode, StringComparison.OrdinalIgnoreCase);

    public bool IsBackground => !IsInline;
}
