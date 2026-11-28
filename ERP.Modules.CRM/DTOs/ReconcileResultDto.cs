namespace ERP.Modules.CRM.DTOs;

/// <summary>Result of <c>POST /api/crm/customers/recalculate-metrics</c>.</summary>
public class RecalculateMetricsResultDto
{
    public int CustomersUpdated { get; set; }
}

/// <summary>
/// Result of <c>POST /api/crm/customers/reconcile</c> (Stage 21, Step 5).
/// Reconcile repairs the <c>CustomerOrders</c> projection from
/// <c>sales."Orders"</c>; it never rewrites the loyalty ledger, only reports
/// differences for a manual <c>points/adjust</c>.
/// </summary>
public class ReconcileResultDto
{
    public int Scanned { get; set; }
    public int Created { get; set; }
    public int Updated { get; set; }
    public int Discrepancies { get; set; }
    public IReadOnlyList<string> Messages { get; set; } = Array.Empty<string>();
}
