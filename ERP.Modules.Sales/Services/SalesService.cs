using System.Text.Json;
using ERP.Core.Data;
using ERP.Core.Events;
using ERP.Core.Exceptions;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.DTOs;
using ERP.Modules.Sales.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.Services;

public class SalesService(SalesDbContext salesDb, CoreDbContext coreDb, IMediator mediator, ILogger<SalesService> logger) : ISalesService
{
    private readonly SalesDbContext _salesDb = salesDb;
    private readonly CoreDbContext _coreDb = coreDb;
    private readonly IMediator _mediator = mediator;
    private readonly ILogger<SalesService> _logger = logger;

    public async Task<OrderDetailsDto> CreateOrderAsync(CreateOrderDto dto, int userId)
    {
        await using var transaction = await _salesDb.Database.BeginTransactionAsync();
        try
        {
            var lines = dto.Items
                .GroupBy(i => i.ItemId)
                .Select(g => new { ItemId = g.Key, Quantity = g.Sum(i => i.Quantity) })
                .ToList();

            var itemIds = lines.Select(l => l.ItemId).ToList();
            var prices = await _coreDb.Items
                .AsNoTracking()
                .Where(i => itemIds.Contains(i.Id))
                .ToDictionaryAsync(i => i.Id, i => i.BasePrice);

            var missing = itemIds.Except(prices.Keys).ToList();
            if (missing.Count > 0)
            {
                throw new KeyNotFoundException(
                    $"Товари з Id={string.Join(",", missing)} не знайдено в каталозі.");
            }

            var order = new Order
            {
                UserId = userId,
                CustomerInfo = JsonSerializer.Serialize(dto.CustomerInfo),
                Status = OrderStatus.Pending,
                WarehouseId = dto.WarehouseId,
            };

            foreach (var line in lines)
            {
                var price = prices[line.ItemId];
                order.Items.Add(new OrderItem
                {
                    ItemId = line.ItemId,
                    Quantity = line.Quantity,
                    PriceAtSale = price,
                });
                order.TotalAmount += line.Quantity * price;
            }

            _salesDb.Orders.Add(order);
            await _salesDb.SaveChangesAsync();

            // Stage 10: the order row exists inside our transaction. Publishing here hands
            // control to the Inventory handler (stock decrement); if it throws, the catch
            // below rolls the order back too. Sales never touches stock tables directly.
            await _mediator.Publish(new OrderCreatedEvent
            {
                OrderId = order.Id,
                WarehouseId = dto.WarehouseId,
                Items = order.Items.Select(i => new OrderStockItem
                {
                    ItemId = i.ItemId,
                    Quantity = i.Quantity,
                }).ToList(),
            });

            await transaction.CommitAsync();

            // Stage 19.2: publish post-commit event for Finance invoicing.
            // The order is already committed, so a publishing failure must not
            // return 500 to the client — the invoice can be generated via /sync.
            try
            {
                var itemCodes = await _coreDb.Items
                    .AsNoTracking()
                    .Where(i => itemIds.Contains(i.Id))
                    .Select(i => new { i.Id, i.Code, i.Name })
                    .ToDictionaryAsync(i => i.Id);

                await _mediator.Publish(new OrderCommittedEvent
                {
                    OrderId = order.Id,
                    UserId = order.UserId,
                    WarehouseId = dto.WarehouseId,
                    CustomerInfo = order.CustomerInfo,
                    TotalAmount = order.TotalAmount,
                    CreatedAt = order.CreatedAt,
                    Items = order.Items.Select(i =>
                    {
                        itemCodes.TryGetValue(i.ItemId, out var item);
                        return new OrderInvoiceItem
                        {
                            ItemId = i.ItemId,
                            Code = item?.Code ?? "—",
                            Name = item?.Name ?? "—",
                            Quantity = i.Quantity,
                            UnitPrice = i.PriceAtSale,
                        };
                    }).ToList(),
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to publish OrderCommittedEvent for order {OrderId}. " +
                    "Invoice can be generated via POST /api/finance/invoices/sync.",
                    order.Id);
            }

            return await GetOrderAsync(order.Id);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    public async Task<IReadOnlyList<OrderDetailsDto>> GetOrdersAsync()
    {
        var orders = await _salesDb.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .OrderByDescending(o => o.Id)
            .ToListAsync();

        return await ToDetailsAsync(orders);
    }

    public async Task<OrderDetailsDto> GetOrderAsync(int id)
    {
        var order = await _salesDb.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення з Id={id} не знайдено.");

        return (await ToDetailsAsync([order])).Single();
    }

    // Allowed transitions (terminal: Shipped, Cancelled).
    // Cancelling requires stock compensation, so it runs in a transaction
    // symmetric to CreateOrderAsync: if the return fails, the status rolls back too.
    private static readonly IReadOnlyDictionary<OrderStatus, OrderStatus[]> AllowedTransitions =
        new Dictionary<OrderStatus, OrderStatus[]>
        {
            [OrderStatus.Pending] = [OrderStatus.Paid, OrderStatus.Cancelled],
            [OrderStatus.Paid] = [OrderStatus.Shipped, OrderStatus.Cancelled],
            [OrderStatus.Shipped] = [],
            [OrderStatus.Cancelled] = [],
        };

    // Allowed payment-status transitions (terminal: Cancelled).
    // Unpaid → Paid | Cancelled
    // Paid   → Cancelled
    // Cancelled → (terminal, no changes)
    private static readonly IReadOnlyDictionary<PaymentStatus, PaymentStatus[]> AllowedPaymentTransitions =
        new Dictionary<PaymentStatus, PaymentStatus[]>
        {
            [PaymentStatus.Unpaid] = [PaymentStatus.Paid, PaymentStatus.Cancelled],
            [PaymentStatus.Paid] = [PaymentStatus.Cancelled],
            [PaymentStatus.Cancelled] = [],
        };

    public async Task<OrderDetailsDto> UpdateOrderStatusAsync(int id, OrderStatus status)
    {
        var order = await _salesDb.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення з Id={id} не знайдено.");

        // Same status is a no-op (idempotent retries).
        if (order.Status == status)
        {
            return await GetOrderAsync(id);
        }

        if (!AllowedTransitions.TryGetValue(order.Status, out var allowed)
            || !allowed.Contains(status))
        {
            throw new InvalidOrderStatusTransitionException(
                order.Status.ToString(), status.ToString());
        }

        await using var transaction = await _salesDb.Database.BeginTransactionAsync();
        try
        {
            var wasPaid = order.Status == OrderStatus.Paid;
            order.Status = status;

            if (status == OrderStatus.Cancelled)
            {
                if (order.WarehouseId is null)
                {
                    throw new InvalidOperationException(
                        $"Неможливо скасувати замовлення {id}: невідомий склад " +
                        "відвантаження, повернення залишків неможливе.");
                }
                order.RefundRequired = wasPaid;
                // Скидаємо статус оплати при скасуванні замовлення:
                // клієнт може запросити новий рахунок на іншу юрособу.
                order.PaymentStatus = PaymentStatus.Unpaid;
            }

            await _salesDb.SaveChangesAsync();

            if (status == OrderStatus.Cancelled)
            {
                await _mediator.Publish(new OrderCancelledEvent
                {
                    OrderId = order.Id,
                    WarehouseId = order.WarehouseId!.Value,
                    WasPaid = wasPaid,
                    TotalAmount = order.TotalAmount,
                    Items = order.Items.Select(i => new OrderStockItem
                    {
                        ItemId = i.ItemId,
                        Quantity = i.Quantity,
                    }).ToList(),
                });
            }

            await transaction.CommitAsync();

            // Stage 19.2: publish post-commit cancellation event for Finance.
            if (status == OrderStatus.Cancelled)
            {
                try
                {
                    await _mediator.Publish(new OrderCancelledCommittedEvent
                    {
                        OrderId = order.Id,
                        WasPaid = wasPaid,
                        TotalAmount = order.TotalAmount,
                        CancelledAt = DateTime.UtcNow,
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Failed to publish OrderCancelledCommittedEvent for order {OrderId}.",
                        order.Id);
                }
            }

            return await GetOrderAsync(id);
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    /// <summary>
    /// Updates only the payment status of an order, without touching the
    /// logistics status (<see cref="OrderStatus"/>) and without creating
    /// any stock movements. Used by Finance when an invoice is marked
    /// paid or cancelled.
    /// </summary>
    public async Task<OrderDetailsDto> UpdateOrderPaymentStatusAsync(int id, PaymentStatus status)
    {
        var order = await _salesDb.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення з Id={id} не знайдено.");

        if (order.PaymentStatus == status)
        {
            return await GetOrderAsync(id);
        }

        if (!AllowedPaymentTransitions.TryGetValue(order.PaymentStatus, out var allowed)
            || !allowed.Contains(status))
        {
            throw new InvalidOperationException(
                $"Неможливо перевести статус оплати замовлення {id} " +
                $"з {order.PaymentStatus} у {status}.");
        }

        order.PaymentStatus = status;
        await _salesDb.SaveChangesAsync();

        return await GetOrderAsync(id);
    }

    private async Task<IReadOnlyList<OrderDetailsDto>> ToDetailsAsync(IReadOnlyList<Order> orders)
    {
        var itemIds = orders.SelectMany(o => o.Items).Select(i => i.ItemId).Distinct().ToList();
        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id);

        return orders.Select(o => new OrderDetailsDto
        {
            Id = o.Id,
            UserId = o.UserId,
            Status = o.Status,
            PaymentStatus = o.PaymentStatus,
            TotalAmount = o.TotalAmount,
            CreatedAt = o.CreatedAt,
            CustomerInfo = o.CustomerInfo,
            RefundRequired = o.RefundRequired,
            Items = o.Items.Select(line =>
            {
                items.TryGetValue(line.ItemId, out var item);
                return new OrderItemDetailsDto
                {
                    Id = line.Id,
                    ItemId = line.ItemId,
                    ItemCode = item?.Code ?? "—",
                    ItemName = item?.Name ?? "—",
                    Quantity = line.Quantity,
                    PriceAtSale = line.PriceAtSale,
                };
            }).ToList(),
        }).ToList();
    }
}
