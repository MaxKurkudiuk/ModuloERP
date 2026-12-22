using ERP.Modules.Inventory.Entities;

namespace ERP.Modules.Inventory.Services;

/// <summary>
/// Journals the integration facts that feed the Analytics read models
/// (Stage 31 Крок 3). Shared by every Inventory write path that changes stock
/// or appends a movements-journal row, so the publish pattern stays in one
/// place: decision D1 — facts are journaled after the business change commits,
/// and a publish failure never turns a committed change into an error (the
/// read side catches up via reconcile/rebuild).
/// </summary>
public interface IStockFactPublisher
{
    /// <summary>
    /// Journals <c>StockLevelChangedIntegrationEvent</c> with the absolute
    /// post-change quantity, so Analytics projects the read model from the
    /// payload alone.
    /// </summary>
    Task PublishStockLevelChangedAsync(
        int warehouseId,
        int itemId,
        int quantity,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Journals <c>StockMovementRecordedIntegrationEvent</c> for an appended
    /// movements-journal row (the Id is assigned by SaveChanges before the
    /// call). The movements read model is fed exclusively by these facts —
    /// the source-journal drain was removed in Stage 31 Крок 3.
    /// </summary>
    Task PublishStockMovementRecordedAsync(
        StockMovement movement,
        CancellationToken cancellationToken = default);
}
