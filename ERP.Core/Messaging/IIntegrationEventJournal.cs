using ERP.Core.DTOs;

namespace ERP.Core.Messaging;

/// <summary>
/// Read contract over the Stage 23 integration-event journal
/// (<c>core."OutboxMessages"</c>) — the single durable event history in every
/// <c>Messaging:Mode</c> (ADR 0001). Introduced by Stage 31 Крок 3 so modules
/// (Analytics first) can replay or inspect published facts through a contract
/// instead of injecting a foreign <c>DbContext</c>.
/// <para>
/// The journal is infrastructure, not a module's business data: rows are
/// written by <see cref="IEventPublisher"/> and dispatched by
/// <c>OutboxProcessor</c>; this interface only reads them. The rows keep both
/// formats the journal has carried — contract-shaped rows (Stage 30 Крок 6 on)
/// and legacy MediatR rows (before it) — distinguished by
/// <see cref="OutboxMessageDto.Type"/> (the full CLR name). Callers filter by
/// the type names they understand.
/// </para>
/// <para>
/// Retention caveat: the Admin cleanup (<c>DELETE /api/core/outbox/processed</c>)
/// deletes processed rows, so a replay can never see history past the last
/// cleanup cutoff. Deployments that rely on journal replay keep the default
/// (no automatic cleanup).
/// </para>
/// </summary>
public interface IIntegrationEventJournal
{
    /// <summary>
    /// Returns one keyset page of journal rows whose <see cref="OutboxMessageDto.Type"/>
    /// is in <paramref name="typeNames"/>, ordered by <c>(OccurredAt, Id)</c>.
    /// Cursor modes: both cursors <c>null</c> starts from the beginning; both
    /// set continues after that exact row (pass the last row's
    /// <c>(OccurredAt, Id)</c>); <paramref name="afterOccurredAt"/> alone
    /// resumes strictly after that timestamp — boundary-timestamp rows may be
    /// returned again, so single-cursor mode is for idempotent consumers only
    /// (the safety-net sweep relies on this). An <paramref name="afterId"/>
    /// without <paramref name="afterOccurredAt"/> is a caller error
    /// (<see cref="InvalidOperationException"/>). Rows are returned regardless
    /// of their processed state — a dispatched row whose consumer projection
    /// failed still belongs in a replay/reconcile.
    /// </summary>
    Task<IReadOnlyList<OutboxMessageDto>> ReadByTypesAsync(
        IReadOnlyCollection<string> typeNames,
        DateTime? afterOccurredAt,
        Guid? afterId,
        int take,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Delivery backlog counters with the same semantics the Admin outbox
    /// status reports: <see cref="JournalBacklogStats.Pending"/> rows still
    /// retrying, <see cref="JournalBacklogStats.Failed"/> rows past the retry
    /// limit, and the newest <c>ProcessedAt</c> across the journal.
    /// </summary>
    Task<JournalBacklogStats> GetBacklogStatsAsync(CancellationToken cancellationToken = default);
}
