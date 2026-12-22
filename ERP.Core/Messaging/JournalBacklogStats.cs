namespace ERP.Core.Messaging;

/// <summary>
/// Delivery-backlog snapshot of the Stage 23 journal
/// (<see cref="IIntegrationEventJournal.GetBacklogStatsAsync"/>). Pending and
/// Failed mirror the Admin outbox status counters; LastProcessedAt is the
/// newest processed moment across the whole journal (null when nothing has
/// been processed yet).
/// </summary>
/// <param name="Pending">Rows not yet processed with retries left.</param>
/// <param name="Failed">Rows not yet processed past the retry limit.</param>
/// <param name="LastProcessedAt">Newest ProcessedAt, or null.</param>
public sealed record JournalBacklogStats(int Pending, int Failed, DateTime? LastProcessedAt);
