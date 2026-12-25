using ERP.Modules.CRM.DTOs;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Repairs the CRM read model (Stage 21, Step 5; Stage 31 Крок 4: by replaying
/// the Stage 23 integration journal through <c>IIntegrationEventJournal</c>
/// instead of reading <c>sales."Orders"</c> — CRM no longer references the
/// Sales module). It upserts <c>CustomerOrders</c>, fixes statuses and dates,
/// recalculates metrics, and logs (never fixes) loyalty-ledger differences —
/// a manual <c>points/adjust</c> is the only sanctioned way to change points.
/// </summary>
public interface ICustomerReconciliationService
{
    Task<ReconcileResultDto> ReconcileAsync(CancellationToken cancellationToken = default);
}
