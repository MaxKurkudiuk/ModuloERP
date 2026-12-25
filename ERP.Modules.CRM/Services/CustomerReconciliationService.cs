using System.Text.Json;
using ERP.Contracts.Sales;
using ERP.Core.DTOs;
using ERP.Core.Messaging;
using ERP.Core.Services;
using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Entities;
using ERP.Modules.CRM.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Rebuilds <c>CustomerOrders</c> by replaying the Stage 23 journal
/// (<c>core."OutboxMessages"</c>) through <see cref="IIntegrationEventJournal"/>
/// — Stage 31 Крок 4 replaced the direct <c>sales."Orders"</c> read, so CRM no
/// longer references the Sales module at all. Used after a missed post-commit
/// event or a corrupted projection. The CRM transaction is the only thing
/// written; loyalty rows are never touched — discrepancies are reported for a
/// manual adjustment.
/// <para>
/// Replay horizon: the journal is the single source, so an order whose facts
/// predate the journal (or were removed by the Admin cleanup — replay
/// deployments keep the default no-cleanup retention, see
/// <see cref="IIntegrationEventJournal"/>) is invisible here; rows imported
/// straight into <c>sales."Orders"</c> need the manual projection fix. The
/// same contract-era caveat the Analytics rebuild documents.
/// </para>
/// <para>
/// Concurrency: reconcile and the live event handlers both write
/// <c>CustomerOrders</c> without a concurrency token — a fact journaled after
/// the replay read but applied before the persist can be overwritten by a
/// stale fold. Same risk class as the Analytics watermark sweep↔rebuild
/// window (Крок 3 carry-over); a repeated run replays the whole journal and
/// converges the state. The status guard below removes the most damaging
/// case — a status rolled back to the committed base.
/// </para>
/// <para>
/// Status guard: an existing row's Status is only rewritten when the journal
/// carried at least one transition fact for that order. Sales swallows a
/// failed status-event publish (logged warning, never fatal), so a
/// committed-only fold must not roll a live-applied Paid/Shipped projection
/// back to Pending — absence of a fact is absence of information, not
/// information of absence. Amounts still repair from the committed fact;
/// revenue/cancel dates stamp only when a transition fact carries them, and
/// a missing projection is still created from the committed base.
/// </para>
/// <para>
/// Fold order: two disjoint passes — committed facts first, then status
/// transitions — so a same-millisecond commit/transition tie can never apply
/// a transition onto a not-yet-created base row (the Крок 3 Analytics rebuild
/// pattern). Each pass pages the journal by the <c>(OccurredAt, Id)</c>
/// keyset cursor; the whole fold lives in memory before anything is written.
/// </para>
/// </summary>
public class CustomerReconciliationService(
    CrmDbContext crmDb,
    IIntegrationEventJournal journal,
    ICustomerMetricsService metrics,
    ILogger<CustomerReconciliationService> logger) : ICustomerReconciliationService
{
    private const int BatchSize = 500;
    private const int MaxMessages = 25;

    // The journal rows carry typeof(T).FullName (same convention as the
    // Analytics ContractProjectionMapper type-name filters).
    private static readonly string[] CommittedTypeNames =
        [typeof(OrderCommittedIntegrationEvent).FullName!];

    private static readonly string[] StatusChangedTypeNames =
        [typeof(OrderStatusChangedIntegrationEvent).FullName!];

    private readonly CrmDbContext _crmDb = crmDb;
    private readonly IIntegrationEventJournal _journal = journal;
    private readonly ICustomerMetricsService _metrics = metrics;
    private readonly ILogger<CustomerReconciliationService> _logger = logger;

    public async Task<ReconcileResultDto> ReconcileAsync(CancellationToken cancellationToken = default)
    {
        var result = new ReconcileResultDto();
        var messages = new List<string>();
        var affectedCustomers = new HashSet<int>();

        var existingCustomerIds = await _crmDb.Customers
            .AsNoTracking()
            .Select(c => c.Id)
            .ToHashSetAsync(cancellationToken);

        // Pass 1 — committed facts: the base row of every projected order.
        // Legacy orders (CustomerId null or <= 0) are skipped exactly like the
        // live projection path does.
        var folds = new Dictionary<int, OrderFold>();
        DateTime? afterOccurredAt = null;
        Guid? afterId = null;
        while (true)
        {
            var rows = await _journal.ReadByTypesAsync(
                CommittedTypeNames, afterOccurredAt, afterId, BatchSize, cancellationToken);
            if (rows.Count == 0)
            {
                break;
            }

            foreach (var row in rows)
            {
                var payload = Deserialize<OrderCommittedIntegrationEvent>(row);
                if (payload is null)
                {
                    continue;
                }

                if (payload.CustomerId is not int customerId || customerId <= 0)
                {
                    continue;
                }

                // Absolute upsert: a redelivered committed fact re-states the
                // same base row (there is one commit per order).
                folds[payload.OrderId] = new OrderFold
                {
                    CustomerId = customerId,
                    TotalAmount = payload.TotalAmount,
                    PointsRedeemed = payload.PointsRedeemed,
                    OrderedAt = EnsureUtc(payload.OccurredAt),
                    Status = CustomerOrderStatus.Pending,
                };
            }

            (afterOccurredAt, afterId) = (rows[^1].OccurredAt, rows[^1].Id);
            if (rows.Count < BatchSize)
            {
                break;
            }
        }

        // Pass 2 — status transitions, in fact-time order, on top of the base
        // rows. An order whose committed row the journal never carried (lost
        // fact) still gets a projection here: the transition event carries
        // customer and amounts too.
        afterOccurredAt = null;
        afterId = null;
        while (true)
        {
            var rows = await _journal.ReadByTypesAsync(
                StatusChangedTypeNames, afterOccurredAt, afterId, BatchSize, cancellationToken);
            if (rows.Count == 0)
            {
                break;
            }

            foreach (var row in rows)
            {
                var payload = Deserialize<OrderStatusChangedIntegrationEvent>(row);
                if (payload is null)
                {
                    continue;
                }

                if (payload.CustomerId is not int customerId || customerId <= 0)
                {
                    continue;
                }

                // ADR 0004 §4: an unknown status string is visible, never
                // silent — log and skip the single event, keep the fold.
                if (!Enum.TryParse<CustomerOrderStatus>(payload.NewStatus, ignoreCase: true, out var newStatus))
                {
                    _logger.LogWarning(
                        "Unknown order status '{Status}' in the journal for order {OrderId}; " +
                        "the transition is skipped by reconcile.",
                        payload.NewStatus, payload.OrderId);
                    continue;
                }

                if (!folds.TryGetValue(payload.OrderId, out var fold))
                {
                    fold = new OrderFold
                    {
                        CustomerId = customerId,
                        OrderedAt = EnsureUtc(payload.OccurredAt),
                    };
                    folds[payload.OrderId] = fold;
                }

                fold.TotalAmount = payload.TotalAmount;
                fold.PointsRedeemed = payload.PointsRedeemed;

                // A journal-carried transition exists for this order — only
                // then may the fold rewrite an existing projection's status
                // (the status guard in the persist block).
                fold.HasTransitionFact = true;

                if (fold.Status != newStatus)
                {
                    fold.Status = newStatus;

                    if (newStatus is CustomerOrderStatus.Paid or CustomerOrderStatus.Shipped)
                    {
                        // First move out of the pre-revenue statuses stamps the
                        // revenue date — the same rule the live path applies.
                        fold.RevenueAt ??= EnsureUtc(payload.OccurredAt);
                    }
                    else if (newStatus == CustomerOrderStatus.Cancelled)
                    {
                        fold.CancelledAt ??= EnsureUtc(payload.OccurredAt);
                    }
                }
            }

            (afterOccurredAt, afterId) = (rows[^1].OccurredAt, rows[^1].Id);
            if (rows.Count < BatchSize)
            {
                break;
            }
        }

        // Persist the fold: create missing projections, repair drifted fields
        // of existing ones. PointsRedeemed and OrderedAt are never rewritten
        // on an existing row — the former belongs to the loyalty ledger, the
        // latter was attested when the row was first projected and the
        // contract carries no creation timestamp.
        foreach (var (orderId, fold) in folds)
        {
            result.Scanned++;

            var customerId = fold.CustomerId;
            if (!existingCustomerIds.Contains(customerId))
            {
                // Without the customer an insert would violate the FK; report
                // rather than fail the whole run.
                AddMessage(messages, result,
                    $"Замовлення {orderId}: клієнта {customerId} немає в CRM.");
                continue;
            }

            var projection = await _crmDb.CustomerOrders
                .FirstOrDefaultAsync(o => o.OrderId == orderId, cancellationToken);

            if (projection is null)
            {
                var now = DateTime.UtcNow;
                _crmDb.CustomerOrders.Add(new CustomerOrder
                {
                    OrderId = orderId,
                    CustomerId = customerId,
                    TotalAmount = fold.TotalAmount,
                    Status = fold.Status,
                    OrderedAt = fold.OrderedAt,
                    RevenueAt = fold.RevenueAt,
                    CancelledAt = fold.CancelledAt,
                    PointsRedeemed = fold.PointsRedeemed,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
                result.Created++;
            }
            else
            {
                var changed = false;

                if (projection.CustomerId != customerId)
                {
                    projection.CustomerId = customerId;
                    changed = true;
                }

                if (projection.TotalAmount != fold.TotalAmount)
                {
                    projection.TotalAmount = fold.TotalAmount;
                    changed = true;
                }

                // Status guard: only a journal-carried transition may rewrite
                // an existing status — a committed-only fold must not roll a
                // live-applied Paid/Shipped projection back to Pending when
                // the status-event publish gap was swallowed upstream.
                if (fold.HasTransitionFact && projection.Status != fold.Status)
                {
                    projection.Status = fold.Status;
                    changed = true;
                }

                if (fold.RevenueAt is { } revenueAt && projection.RevenueAt is null)
                {
                    projection.RevenueAt = revenueAt;
                    changed = true;
                }

                if (fold.CancelledAt is { } cancelledAt && projection.CancelledAt is null)
                {
                    projection.CancelledAt = cancelledAt;
                    changed = true;
                }

                if (changed)
                {
                    projection.UpdatedAt = DateTime.UtcNow;
                    result.Updated++;
                }
            }

            affectedCustomers.Add(customerId);
        }

        await _crmDb.SaveChangesAsync(cancellationToken);

        // Ledger differences are reported, never repaired here (same policy as
        // the pre-Крок-4 read of sales."Orders").
        foreach (var chunk in folds.Keys.Chunk(BatchSize))
        {
            var orderIds = chunk.ToList();
            var redeemedByOrder = await _crmDb.LoyaltyTransactions
                .AsNoTracking()
                .Where(t => t.OrderId != null
                    && orderIds.Contains(t.OrderId.Value)
                    && t.Type == LoyaltyTransactionType.Redeem)
                .ToDictionaryAsync(t => t.OrderId!.Value, t => t.Points, cancellationToken);

            foreach (var orderId in orderIds)
            {
                if (folds[orderId].PointsRedeemed <= 0)
                {
                    continue;
                }

                redeemedByOrder.TryGetValue(orderId, out var redeemed);
                if (redeemed != folds[orderId].PointsRedeemed)
                {
                    AddMessage(messages, result,
                        $"Замовлення {orderId}: у замовленні списано {folds[orderId].PointsRedeemed} " +
                        $"бал(ів), у ledger — {redeemed}.");
                }
            }
        }

        foreach (var customerId in affectedCustomers)
        {
            await _metrics.RecalculateAsync(customerId, cancellationToken);
        }

        _logger.LogInformation(
            "CRM reconcile scanned {Scanned} order(s): {Created} created, {Updated} updated, " +
            "{Discrepancies} discrepanc(ies).",
            result.Scanned, result.Created, result.Updated, result.Discrepancies);

        result.Messages = messages;
        return result;
    }

    /// <summary>
    /// Deserializes a journal row with the exact options the writer used
    /// (<see cref="OutboxJson.Options"/>). A row that cannot be decoded is
    /// logged and skipped — one bad row must never abort a replay (ADR 0004
    /// §4: visible, never silent).
    /// </summary>
    private T? Deserialize<T>(OutboxMessageDto row) where T : class
    {
        if (string.IsNullOrEmpty(row.Payload))
        {
            _logger.LogWarning(
                "Journal row {RowId} ({Type}): the payload is empty; skipped.",
                row.Id, row.Type);
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(row.Payload, OutboxJson.Options);
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(
                ex,
                "Journal row {RowId} ({Type}): the payload could not be deserialized; skipped.",
                row.Id, row.Type);
            return null;
        }
    }

    private static void AddMessage(
        List<string> messages, ReconcileResultDto result, string message)
    {
        result.Discrepancies++;

        if (messages.Count < MaxMessages)
        {
            messages.Add(message);
        }
    }

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    /// <summary>
    /// One order's reconciled state, folded from the journal facts in
    /// <c>(OccurredAt, Id)</c> order.
    /// </summary>
    private sealed class OrderFold
    {
        public int CustomerId { get; set; }
        public decimal TotalAmount { get; set; }
        public int PointsRedeemed { get; set; }
        public DateTime OrderedAt { get; set; }
        public CustomerOrderStatus Status { get; set; } = CustomerOrderStatus.Pending;
        public DateTime? RevenueAt { get; set; }
        public DateTime? CancelledAt { get; set; }

        /// <summary>
        /// True once a journal-carried status transition touched the fold.
        /// The persist block only rewrites an existing projection's status
        /// when this holds (the status guard — see the class remarks).
        /// </summary>
        public bool HasTransitionFact { get; set; }
    }
}