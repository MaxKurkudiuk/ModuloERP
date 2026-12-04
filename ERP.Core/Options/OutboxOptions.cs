namespace ERP.Core.Options;

/// <summary>
/// Configuration for the transactional outbox (Stage 23), bound from the
/// <c>Outbox</c> section in <c>appsettings.json</c>.
/// </summary>
public class OutboxOptions
{
    public const string SectionName = "Outbox";

    /// <summary>Runs the polling loop; tests disable it and call RunOnceAsync directly.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Seconds between polling cycles (minimum 1).</summary>
    public int PollIntervalSeconds { get; set; } = 5;

    /// <summary>Maximum number of pending rows processed per cycle (minimum 1).</summary>
    public int BatchSize { get; set; } = 50;

    /// <summary>Attempt limit written to new outbox rows.</summary>
    public int MaxRetries { get; set; } = 5;
}
