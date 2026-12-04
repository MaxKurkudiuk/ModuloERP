namespace ERP.Core.Entities;

/// <summary>
/// Transactional outbox row (Stage 23). A message is written in the same
/// transaction as the business change and published to MediatR after the
/// commit by <c>OutboxProcessor</c>, so a crash cannot lose a side effect.
/// <para>
/// <see cref="Payload"/> holds the serialized event (JSON). <see cref="Type"/>
/// is the event's full CLR type name, used to deserialize it again.
/// </para>
/// </summary>
public class OutboxMessage
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>When the business change happened (UTC).</summary>
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;

    /// <summary>Set once the message was published; <c>null</c> means pending.</summary>
    public DateTime? ProcessedAt { get; set; }

    /// <summary>Full CLR type name of the event stored in <see cref="Payload"/>.</summary>
    public string Type { get; set; } = string.Empty;

    /// <summary>Serialized event payload (JSON).</summary>
    public string Payload { get; set; } = string.Empty;

    /// <summary>Last publish error, if any (truncated to the column size).</summary>
    public string? Error { get; set; }

    /// <summary>Number of failed publish attempts so far.</summary>
    public int Retries { get; set; }

    /// <summary>Attempt limit; reaching it leaves the row for an Admin to retry.</summary>
    public int MaxRetries { get; set; } = 5;
}
