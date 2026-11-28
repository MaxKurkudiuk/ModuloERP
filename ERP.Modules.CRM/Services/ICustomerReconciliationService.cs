using ERP.Modules.CRM.DTOs;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Repairs the CRM read model from Sales (Stage 21, Step 5). Read-only against
/// the <c>sales</c> schema: it upserts <c>CustomerOrders</c>, fixes statuses and
/// dates, recalculates metrics, and logs (never fixes) loyalty-ledger
/// differences — a manual <c>points/adjust</c> is the only sanctioned way to
/// change points.
/// </summary>
public interface ICustomerReconciliationService
{
    Task<ReconcileResultDto> ReconcileAsync(CancellationToken cancellationToken = default);
}
