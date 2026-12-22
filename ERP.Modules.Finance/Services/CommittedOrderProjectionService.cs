using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ERP.Modules.Finance.Services;

/// <inheritdoc cref="ICommittedOrderProjectionService"/>
/// <remarks>
/// Stage 31 Крок 2 (ADR 0003): the projection is Finance's own record of
/// committed orders, written from the same OrderCommitted fact that creates
/// the invoice. Dual mode runs the legacy handler and the bus consumer
/// concurrently for one event — the unique OrderId key makes the loser of the
/// race a logged no-op instead of a retry storm.
/// </remarks>
public class CommittedOrderProjectionService(
    FinanceDbContext financeDb,
    ILogger<CommittedOrderProjectionService> logger) : ICommittedOrderProjectionService
{
    private readonly FinanceDbContext _financeDb = financeDb;
    private readonly ILogger<CommittedOrderProjectionService> _logger = logger;

    public async Task RecordAsync(CommittedOrderProjectionData data, CancellationToken cancellationToken = default)
    {
        // Idempotency: OrderId is the natural key; a redelivered event
        // carries the identical immutable snapshot and is skipped.
        var exists = await _financeDb.CommittedOrders
            .AnyAsync(o => o.OrderId == data.OrderId, cancellationToken);
        if (exists)
        {
            _logger.LogDebug(
                "Committed order {OrderId} already projected; skipping.", data.OrderId);
            return;
        }

        // The header and its lines must land together. Without a transaction
        // a crash between the two SaveChanges leaves a projection without
        // lines, and the replay above would skip it.
        var transaction = _financeDb.Database.CurrentTransaction is null
            ? await _financeDb.Database.BeginTransactionAsync(cancellationToken)
            : null;
        try
        {
            _financeDb.CommittedOrders.Add(new CommittedOrder
            {
                OrderId = data.OrderId,
                CustomerName = data.CustomerName,
                CustomerInfo = data.CustomerInfo,
                Subtotal = data.Subtotal,
                TotalAmount = data.TotalAmount,
                CommittedAt = data.CommittedAt,
                CreatedAt = DateTime.UtcNow,
            });
            await _financeDb.SaveChangesAsync(cancellationToken);

            foreach (var line in data.Lines)
            {
                _financeDb.CommittedOrderLines.Add(new CommittedOrderLine
                {
                    OrderId = data.OrderId,
                    ItemId = line.ItemId,
                    Code = line.Code,
                    Name = line.Name,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                });
            }
            await _financeDb.SaveChangesAsync(cancellationToken);

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            _logger.LogDebug(
                "Committed order {OrderId} projected ({LineCount} lines).",
                data.OrderId, data.Lines.Count);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException
                                               { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Dual mode: the legacy handler and the bus consumer recorded the
            // same event concurrently; the identical snapshot is already in.
            _logger.LogDebug(
                ex,
                "Committed order {OrderId} was projected concurrently; skipping.",
                data.OrderId);
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }
}