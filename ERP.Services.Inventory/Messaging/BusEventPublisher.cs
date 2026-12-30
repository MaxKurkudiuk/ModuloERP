using ERP.Contracts.Common;
using ERP.Core.Messaging;
using ERP.Modules.Inventory.Data;
using MassTransit;

namespace ERP.Services.Inventory.Messaging;

/// <summary>
/// Stage 32 Крок 2: local <see cref="IEventPublisher"/> for the extracted
/// Inventory service. The monolith journals contracts in the Stage 23 core
/// outbox; this service publishes through the MassTransit bus, whose EF outbox
/// (registered by <c>ConfigureInventoryMessaging</c>) persists the fact in
/// <c>inventory."OutboxMessage"</c> and delivers it after the ambient commit.
/// <para>
/// MassTransit 8.5.13 only <i>tracks</i> the outbox rows in the DbContext —
/// they reach the database on the next <c>SaveChangesAsync</c>. Every module
/// write path publishes <b>after</b> its own business commit, so this publisher
/// must flush the context itself; otherwise a post-commit publish is silently
/// dropped when the scope disposes (verified against the Stage 30 bus-outbox
/// source notes). Call sites keep their try/catch + warning-log pattern, so a
/// publish failure never turns a committed business change into a 500.
/// </para>
/// </summary>
public sealed class BusEventPublisher(
    IPublishEndpoint publishEndpoint,
    InventoryDbContext inventoryDb,
    ILogger<BusEventPublisher> logger) : IEventPublisher
{
    private readonly IPublishEndpoint _publishEndpoint = publishEndpoint;
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly ILogger<BusEventPublisher> _logger = logger;

    public async Task PublishAsync<T>(T message, CancellationToken cancellationToken = default)
        where T : IntegrationEvent
    {
        // Stamp the request correlation (X-Correlation-Id) onto the envelope,
        // mirroring ERP.Core's EventPublisher. Only an unset id is filled.
        if (message.CorrelationId is null && CorrelationContext.CurrentCorrelationId is { } correlationId)
            message.CorrelationId = correlationId;

        try
        {
            await _publishEndpoint.Publish(message, cancellationToken);
            // Persist the tracked OutboxState/OutboxMessage rows. The business
            // change already committed; this is the same crash-window as the
            // monolith's D1 journal (repairable via rebuild/reconcile).
            await _inventoryDb.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // The bus outbox should already have persisted the fact; a throw
            // here means the delivery side failed. Log and rethrow so the
            // caller's existing warning-log pattern records the lost fact.
            _logger.LogDebug(ex, "Bus publish failed for {EventType}.", typeof(T).Name);
            throw;
        }
    }
}