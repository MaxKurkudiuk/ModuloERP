using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Core.Messaging;
using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Services;

/// <inheritdoc cref="IIntegrationEventJournal"/>
/// <remarks>
/// Stage 31 Крок 3. Reads <c>core."OutboxMessages"</c> through
/// <see cref="CoreDbContext"/> — the same rows the Admin outbox endpoints and
/// <see cref="OutboxProcessor"/> work on. Read-only: the write path stays
/// <see cref="IOutbox"/>/<see cref="IEventPublisher"/>.
/// </remarks>
public sealed class IntegrationEventJournal(CoreDbContext db) : IIntegrationEventJournal
{
    private readonly CoreDbContext _db = db;

    public async Task<IReadOnlyList<OutboxMessageDto>> ReadByTypesAsync(
        IReadOnlyCollection<string> typeNames,
        DateTime? afterOccurredAt,
        Guid? afterId,
        int take,
        CancellationToken cancellationToken = default)
    {
        if (typeNames is null || typeNames.Count == 0)
        {
            throw new InvalidOperationException(
                "Journal replay requires at least one type name.");
        }

        var query = _db.OutboxMessages
            .AsNoTracking()
            .Where(m => typeNames.Contains(m.Type));

        // Keyset on (OccurredAt, Id): OccurredAt alone is not unique (two rows
        // can share a millisecond), and Id is the stable tie-breaker (the
        // processor's own poll ordering keys on OccurredAt alone).
        if (afterOccurredAt is not null && afterId is not null)
        {
            var cursorAt = afterOccurredAt.Value;
            var cursorId = afterId.Value;
            query = query.Where(m =>
                m.OccurredAt > cursorAt
                || (m.OccurredAt == cursorAt && m.Id > cursorId));
        }
        else if (afterOccurredAt is not null)
        {
            // Single-cursor mode: strictly after the watermark. Boundary rows
            // may repeat across pages — idempotent consumers only (the
            // safety-net sweep relies on this).
            var watermark = afterOccurredAt.Value;
            query = query.Where(m => m.OccurredAt > watermark);
        }
        else if (afterId is not null)
        {
            throw new InvalidOperationException(
                "Journal replay cursor is invalid: afterId requires afterOccurredAt.");
        }

        var batchSize = Math.Max(take, 1);

        return await query
            .OrderBy(m => m.OccurredAt)
            .ThenBy(m => m.Id)
            .Take(batchSize)
            .Select(m => new OutboxMessageDto
            {
                Id = m.Id,
                Type = m.Type,
                Status = m.ProcessedAt != null
                    ? "Processed"
                    : m.Retries >= m.MaxRetries ? "Failed" : "Pending",
                OccurredAt = m.OccurredAt,
                ProcessedAt = m.ProcessedAt,
                Retries = m.Retries,
                MaxRetries = m.MaxRetries,
                Error = m.Error,
                Payload = m.Payload,
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<JournalBacklogStats> GetBacklogStatsAsync(
        CancellationToken cancellationToken = default)
    {
        var pending = await _db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null && m.Retries < m.MaxRetries, cancellationToken);

        var failed = await _db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null && m.Retries >= m.MaxRetries, cancellationToken);

        var lastProcessedAt = await _db.OutboxMessages
            .Where(m => m.ProcessedAt != null)
            .MaxAsync(m => m.ProcessedAt, cancellationToken);

        return new JournalBacklogStats(pending, failed, lastProcessedAt);
    }
}
