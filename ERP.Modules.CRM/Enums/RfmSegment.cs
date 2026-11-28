namespace ERP.Modules.CRM.Enums;

/// <summary>
/// RFM segment. Stable English keys are persisted; Ukrainian labels live on
/// the frontend. Recomputed by <c>CustomerMetricsService</c>.
/// </summary>
public enum RfmSegment
{
    New,        // Ще немає доходних замовлень
    Champions,  // R≥4, F≥4, M≥4
    Loyal,      // R≥3, F≥3
    Potential,  // R≥4
    AtRisk,     // R≤2, F≥3
    Lost,       // R≤2, F≤2
    Regular     // Решта
}
