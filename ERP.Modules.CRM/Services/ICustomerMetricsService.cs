namespace ERP.Modules.CRM.Services;

/// <summary>
/// Recomputes the customer metrics shown on the card and used for tier
/// assignment (Stage 21, Step 5). Metrics are derived from the
/// <see cref="Entities.CustomerOrder"/> projection, never from Sales directly,
/// so the one write path (event handlers / reconcile) stays authoritative.
/// </summary>
public interface ICustomerMetricsService
{
    /// <summary>
    /// Recomputes LTV, pipeline, order dates, RFM and tier for one customer.
    /// Returns <c>false</c> when the customer does not exist (handlers treat
    /// that as a no-op rather than an error).
    /// </summary>
    Task<bool> RecalculateAsync(int customerId, CancellationToken cancellationToken = default);

    /// <summary>Recomputes every customer in bounded batches; returns how many were updated.</summary>
    Task<int> RecalculateAllAsync(CancellationToken cancellationToken = default);
}
