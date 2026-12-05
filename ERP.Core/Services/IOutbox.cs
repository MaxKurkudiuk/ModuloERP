namespace ERP.Core.Services;

/// <summary>
/// Transactional outbox (Stage 23). Call <see cref="EnqueueAsync"/> while the
/// business transaction is open (or right after it commits) to persist an
/// event that must be delivered even if the process restarts.
/// </summary>
public interface IOutbox
{
    /// <summary>
    /// Adds the serialized <paramref name="payload"/> to <c>core."OutboxMessages"</c>
    /// and saves it immediately, so the row commits with the caller's pending
    /// changes. Delivery is handled later by <c>OutboxProcessor</c>.
    /// </summary>
    /// <param name="type">Full CLR type name of the event (used to deserialize it).</param>
    /// <param name="payload">Event instance to serialize as JSON.</param>
    Task EnqueueAsync(string type, object payload, CancellationToken ct = default);
}
