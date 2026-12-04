using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Core.Services;

/// <summary>
/// Scoped <see cref="IOutbox"/> implementation (Stage 23). It writes through
/// <see cref="CoreDbContext"/> so the row shares the context's transaction with
/// any pending business changes; <see cref="EnqueueAsync"/> saves immediately,
/// which makes a standalone enqueue durable as well.
/// </summary>
public sealed class Outbox(
    CoreDbContext db,
    IOptions<OutboxOptions> options,
    ILogger<Outbox> logger) : IOutbox
{
    private readonly CoreDbContext _db = db;
    private readonly OutboxOptions _options = options.Value;
    private readonly ILogger<Outbox> _logger = logger;

    public async Task EnqueueAsync(string type, object payload, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentNullException.ThrowIfNull(payload);

        var maxRetries = _options.MaxRetries > 0 ? _options.MaxRetries : 5;
        var message = new OutboxMessage
        {
            Id = Guid.NewGuid(),
            OccurredAt = DateTime.UtcNow,
            Type = type,
            Payload = JsonSerializer.Serialize(payload, OutboxJson.Options),
            MaxRetries = maxRetries,
        };

        _db.OutboxMessages.Add(message);
        await _db.SaveChangesAsync(ct);

        _logger.LogDebug(
            "Enqueued outbox message {OutboxId} of type '{Type}'.",
            message.Id,
            type);
    }
}
