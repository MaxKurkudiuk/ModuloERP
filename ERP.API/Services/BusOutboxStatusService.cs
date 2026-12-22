using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Modules.Finance.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Sales.Data;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;

namespace ERP.API.Services;

/// <summary>
/// Per-context MassTransit bus outbox counters for the admin status endpoint
/// (Stage 30, Крок 4). Lives at the API level because ERP.Core cannot see the
/// module contexts; each publishing context owns its own
/// <c>OutboxMessage</c>/<c>OutboxState</c> tables (AddMassTransitOutbox
/// migrations).
/// </summary>
public interface IBusOutboxStatusService
{
    Task<IReadOnlyList<OutboxContextStatusDto>> GetContextStatusAsync(
        CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IBusOutboxStatusService"/>
public sealed class BusOutboxStatusService(
    CoreDbContext coreDb,
    SalesDbContext salesDb,
    InventoryDbContext inventoryDb,
    FinanceDbContext financeDb,
    PurchasingDbContext purchasingDb) : IBusOutboxStatusService
{
    public async Task<IReadOnlyList<OutboxContextStatusDto>> GetContextStatusAsync(
        CancellationToken cancellationToken = default)
    {
        return
        [
            await QueryAsync("core", coreDb, cancellationToken),
            await QueryAsync("sales", salesDb, cancellationToken),
            await QueryAsync("inventory", inventoryDb, cancellationToken),
            await QueryAsync("finance", financeDb, cancellationToken),
            await QueryAsync("purchasing", purchasingDb, cancellationToken),
        ];
    }

    /// <summary>
    /// Counts one context's bus outbox. Delivered rows are deleted by the
    /// MassTransit delivery service, so every remaining row is undelivered;
    /// rows at or below the outbox's last sent sequence number were passed
    /// over without a successful send (in practice: messages with a missing
    /// destination address, skipped in a mixed batch) and count as failed.
    /// A send fault breaks the batch before the cursor advances, so its row
    /// stays above the cursor and is retried — it remains pending.
    /// </summary>
    private static async Task<OutboxContextStatusDto> QueryAsync<TContext>(
        string context, TContext db, CancellationToken cancellationToken)
        where TContext : DbContext
    {
        var messages = db.Set<OutboxMessage>().AsNoTracking();
        var states = db.Set<OutboxState>().AsNoTracking();

        var total = await messages.CountAsync(cancellationToken);
        var failed = await messages.CountAsync(
            m => states.Any(s => s.OutboxId == m.OutboxId
                && s.LastSequenceNumber.HasValue
                && m.SequenceNumber <= s.LastSequenceNumber.Value),
            cancellationToken);
        var lastProcessedAt = await states
            .Where(s => s.Delivered != null)
            .Select(s => s.Delivered)
            .MaxAsync(cancellationToken);

        return new OutboxContextStatusDto
        {
            Context = context,
            Pending = total - failed,
            Failed = failed,
            LastProcessedAt = lastProcessedAt,
        };
    }
}
