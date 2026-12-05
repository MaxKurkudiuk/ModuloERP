using ERP.Core.Data;
using ERP.Core.DTOs;
using ERP.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Core.Services;

/// <summary>
/// Scoped <see cref="IOutboxAdminService"/> (Stage 23, Step 5). Reads and edits
/// the outbox through <see cref="CoreDbContext"/>; the publish cycle is delegated
/// to the singleton <see cref="OutboxProcessor"/>, which serializes it against the
/// polling loop.
/// </summary>
public sealed class OutboxAdminService(
    CoreDbContext db,
    OutboxProcessor processor) : IOutboxAdminService
{
    private const int DefaultPageSize = 25;
    private const int MaxPageSize = 100;

    private readonly CoreDbContext _db = db;
    private readonly OutboxProcessor _processor = processor;

    public async Task<OutboxPageDto> GetMessagesAsync(
        OutboxQuery query, CancellationToken cancellationToken = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = query.PageSize <= 0
            ? DefaultPageSize
            : Math.Min(query.PageSize, MaxPageSize);

        var rows = _db.OutboxMessages.AsNoTracking();
        if (query.Processed is bool processed)
        {
            rows = processed
                ? rows.Where(m => m.ProcessedAt != null)
                : rows.Where(m => m.ProcessedAt == null);
        }

        var totalCount = await rows.CountAsync(cancellationToken);
        var items = await rows
            .OrderByDescending(m => m.OccurredAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return new OutboxPageDto
        {
            Items = items.Select(Map).ToList(),
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<OutboxStatusDto> GetStatusAsync(
        CancellationToken cancellationToken = default)
    {
        var pending = await _db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null && m.Retries < m.MaxRetries, cancellationToken);
        var failed = await _db.OutboxMessages
            .CountAsync(m => m.ProcessedAt == null && m.Retries >= m.MaxRetries, cancellationToken);
        var processed = await _db.OutboxMessages
            .CountAsync(m => m.ProcessedAt != null, cancellationToken);
        var lastProcessedAt = await _db.OutboxMessages
            .Where(m => m.ProcessedAt != null)
            .MaxAsync(m => m.ProcessedAt, cancellationToken);

        return new OutboxStatusDto
        {
            Pending = pending,
            Failed = failed,
            Processed = processed,
            LastProcessedAt = lastProcessedAt,
            CheckedAt = DateTime.UtcNow,
        };
    }

    public async Task<OutboxMessageDto?> RetryAsync(
        Guid id, CancellationToken cancellationToken = default)
    {
        var message = await _db.OutboxMessages
            .SingleOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (message is null)
        {
            return null;
        }

        // A retry is also a deliberate replay of a processed row: consumers are
        // idempotent (Stage 23, Step 4), so the duplicate delivery is safe.
        message.ProcessedAt = null;
        message.Retries = 0;
        message.Error = null;
        await _db.SaveChangesAsync(cancellationToken);

        return Map(message);
    }

    public async Task<OutboxProcessNowDto> ProcessNowAsync(
        CancellationToken cancellationToken = default)
        => new() { Attempted = await _processor.RunOnceAsync(cancellationToken) };

    public async Task<OutboxCleanupDto> DeleteProcessedAsync(
        int olderThanDays, CancellationToken cancellationToken = default)
    {
        if (olderThanDays < 0)
        {
            throw new InvalidOperationException(
                "Кількість днів для очищення не може бути від'ємною.");
        }

        var cutoff = DateTime.UtcNow.AddDays(-olderThanDays);
        var deleted = await _db.OutboxMessages
            .Where(m => m.ProcessedAt != null && m.ProcessedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

        return new OutboxCleanupDto
        {
            Deleted = deleted,
            Cutoff = cutoff,
        };
    }

    private static OutboxMessageDto Map(OutboxMessage message) => new()
    {
        Id = message.Id,
        Type = message.Type,
        Status = message.ProcessedAt is not null
            ? "Processed"
            : message.Retries >= message.MaxRetries ? "Failed" : "Pending",
        OccurredAt = message.OccurredAt,
        ProcessedAt = message.ProcessedAt,
        Retries = message.Retries,
        MaxRetries = message.MaxRetries,
        Error = message.Error,
        Payload = message.Payload,
    };
}
