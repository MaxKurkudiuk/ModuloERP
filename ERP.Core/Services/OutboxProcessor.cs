using System.Text.Json;
using ERP.Contracts.Common;
using ERP.Core.Data;
using ERP.Core.Entities;
using ERP.Core.Messaging;
using ERP.Core.Options;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ERP.Core.Services;

/// <summary>
/// Publishes pending <see cref="OutboxMessage"/> rows (Stage 23, Step 2).
/// Runs as a hosted service on a configurable timer; each message is
/// processed in its own DI scope, then marked processed or failed. Legacy
/// rows keep their MediatR dispatch; contract-shaped rows (Stage 30 Крок 6)
/// go through the <see cref="IOutboxContractDispatcher"/> registered for the
/// effective Messaging:Mode. A failing row never stops the batch: its retry
/// counter grows until <see cref="OutboxMessage.MaxRetries"/> and an Admin
/// can retry it later.
/// </summary>
public sealed class OutboxProcessor : BackgroundService
{
    private const int MaxErrorLength = 2000;

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<OutboxOptions> _options;
    private readonly ILogger<OutboxProcessor> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public OutboxProcessor(
        IServiceScopeFactory scopeFactory,
        IOptions<OutboxOptions> options,
        ILogger<OutboxProcessor> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var options = _options.Value;
        if (!options.Enabled)
        {
            _logger.LogInformation("Outbox processor is disabled (Outbox:Enabled=false).");
            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(1, options.PollIntervalSeconds));
        _logger.LogInformation(
            "Outbox processor started; polling every {IntervalSeconds}s with batch size {BatchSize}.",
            interval.TotalSeconds,
            Math.Max(1, options.BatchSize));

        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // A database hiccup or an unexpected failure must not kill the
                // worker; the next tick retries the same pending rows.
                _logger.LogError(ex, "Outbox processing cycle failed.");
            }
        }
        while (await WaitForNextTickAsync(timer, stoppingToken));

        _logger.LogInformation("Outbox processor stopped.");
    }

    /// <summary>
    /// Processes one batch of pending rows. Public so the Admin
    /// <c>process-now</c> endpoint and tests can run a cycle on demand.
    /// Returns the number of rows the batch attempted.
    /// </summary>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var batchSize = Math.Max(1, _options.Value.BatchSize);
            var batch = await LoadBatchAsync(batchSize, ct);

            foreach (var message in batch)
            {
                if (ct.IsCancellationRequested)
                {
                    // Leave the rest pending; the next start picks them up.
                    break;
                }

                await ProcessMessageAsync(message, ct);
            }

            return batch.Count;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<OutboxMessage>> LoadBatchAsync(
        int batchSize, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();

        return await db.OutboxMessages
            .AsNoTracking()
            .Where(m => m.ProcessedAt == null && m.Retries < m.MaxRetries)
            .OrderBy(m => m.OccurredAt)
            .Take(batchSize)
            .ToListAsync(ct);
    }

    private async Task ProcessMessageAsync(OutboxMessage message, CancellationToken ct)
    {
        try
        {
            // Stage 30 Крок 6 (decision D1): the journal keeps one
            // mode-independent format; the delivery side branches on the
            // stored type. Legacy rows keep their MediatR dispatch unchanged
            // (backward compat with rows enqueued before the publisher
            // migration); contract rows go to the dispatcher ConfigureMessaging
            // registered for the effective Messaging:Mode.
            using (var scope = _scopeFactory.CreateScope())
            {
                var provider = scope.ServiceProvider;
                var contract = TryDeserializeContract(message);
                if (contract is not null)
                {
                    var dispatcher = provider.GetRequiredService<IOutboxContractDispatcher>();
                    await dispatcher.DispatchAsync(contract, ct);
                }
                else
                {
                    var notification = Deserialize(message);

                    // A fresh scope per message: handlers get their own
                    // DbContexts and a failure cannot poison the next
                    // message's unit of work.
                    var mediator = provider.GetRequiredService<IMediator>();
                    await mediator.Publish(notification, ct);
                }
            }

            await MarkProcessedAsync(message.Id, ct);
            _logger.LogDebug(
                "Published outbox message {OutboxId} of type '{Type}'.",
                message.Id,
                message.Type);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Shutdown: keep the row pending so the next run retries it.
            throw;
        }
        catch (Exception ex)
        {
            await MarkFailedAsync(message, ex, ct);
        }
    }

    /// <summary>
    /// Returns the integration contract behind a journal row, or <c>null</c>
    /// when the row is a legacy MediatR notification. Shares
    /// <see cref="ResolveEventType"/> with the legacy path; the
    /// <see cref="IntegrationEvent"/> base-type check is what splits the two
    /// formats. A contract row whose type cannot be resolved fails like any
    /// other row (retry counter + Admin retry), never silently drops.
    /// </summary>
    private static IntegrationEvent? TryDeserializeContract(OutboxMessage message)
    {
        var type = ResolveEventType(message.Type);
        if (type is null || !typeof(IntegrationEvent).IsAssignableFrom(type))
        {
            return null;
        }

        return JsonSerializer.Deserialize(message.Payload, type, OutboxJson.Options)
            as IntegrationEvent
            ?? throw new InvalidOperationException(
                $"Порожній payload для події '{message.Type}'.");
    }

    private static INotification Deserialize(OutboxMessage message)
    {
        var eventType = ResolveEventType(message.Type)
            ?? throw new InvalidOperationException(
                $"Не вдалося знайти тип події '{message.Type}'.");

        var payload = JsonSerializer.Deserialize(
            message.Payload, eventType, OutboxJson.Options)
            ?? throw new InvalidOperationException(
                $"Порожній payload для події '{message.Type}'.");

        return payload as INotification
            ?? throw new InvalidOperationException(
                $"Тип '{message.Type}' не є INotification.");
    }

    private static Type? ResolveEventType(string typeName)
    {
        var type = Type.GetType(typeName, throwOnError: false);
        if (type is not null)
        {
            return type;
        }

        // Rows store the full CLR name (not assembly-qualified), so fall back to
        // scanning the loaded module assemblies.
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            try
            {
                type = assembly.GetType(typeName, throwOnError: false);
                if (type is not null)
                {
                    return type;
                }
            }
            catch (Exception)
            {
                // Dynamic/reflection-only assemblies can reject GetType; skip them.
            }
        }

        return null;
    }

    private async Task MarkProcessedAsync(Guid id, CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();
        var now = DateTime.UtcNow;

        await db.OutboxMessages
            .Where(m => m.Id == id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.ProcessedAt, now)
                .SetProperty(m => m.Error, (string?)null), ct);
    }

    private async Task MarkFailedAsync(
        OutboxMessage message, Exception exception, CancellationToken ct)
    {
        var retries = message.Retries + 1;
        var error = exception.Message.Length > MaxErrorLength
            ? exception.Message[..MaxErrorLength]
            : exception.Message;

        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CoreDbContext>();

        await db.OutboxMessages
            .Where(m => m.Id == message.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(m => m.Retries, retries)
                .SetProperty(m => m.Error, error), ct);

        _logger.LogWarning(
            exception,
            "Failed to publish outbox message {OutboxId} of type '{Type}' " +
            "(attempt {Retries} of {MaxRetries}).",
            message.Id,
            message.Type,
            retries,
            message.MaxRetries);
    }

    private static async Task<bool> WaitForNextTickAsync(
        PeriodicTimer timer, CancellationToken ct)
    {
        try
        {
            return await timer.WaitForNextTickAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }
    }

    public override void Dispose()
    {
        _gate.Dispose();
        base.Dispose();
    }
}
