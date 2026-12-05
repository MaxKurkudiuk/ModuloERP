using ERP.Core.DTOs;

namespace ERP.Core.Services;

/// <summary>
/// Admin operations over the transactional outbox (Stage 23, Step 5): inspect
/// the queue, retry a row, run a publish cycle on demand and purge the archive.
/// Delivery itself stays in <see cref="OutboxProcessor"/>; this service only
/// exposes it to the Admin API.
/// </summary>
public interface IOutboxAdminService
{
    Task<OutboxPageDto> GetMessagesAsync(
        OutboxQuery query, CancellationToken cancellationToken = default);

    Task<OutboxStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Puts a row back into the queue (<c>ProcessedAt</c>/<c>Error</c> cleared,
    /// retries reset). Returns <c>null</c> when the id does not exist. Replaying
    /// a processed row is allowed because every consumer is idempotent.
    /// </summary>
    Task<OutboxMessageDto?> RetryAsync(Guid id, CancellationToken cancellationToken = default);

    Task<OutboxProcessNowDto> ProcessNowAsync(CancellationToken cancellationToken = default);

    /// <summary>Deletes processed rows older than <paramref name="olderThanDays"/> days.</summary>
    Task<OutboxCleanupDto> DeleteProcessedAsync(
        int olderThanDays, CancellationToken cancellationToken = default);
}
