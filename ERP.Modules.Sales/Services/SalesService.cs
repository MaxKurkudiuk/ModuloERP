using System.Text.Json;
using ERP.Contracts.Core;
using ERP.Contracts.Sales;
using ERP.Core.Contracts;
using ERP.Core.Events;
using ERP.Core.Exceptions;
using ERP.Core.Messaging;
using ERP.Core.Services;
using ERP.Modules.Sales.Data;
using ERP.Modules.Sales.DTOs;
using ERP.Modules.Sales.Entities;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Sales.Services;

public class SalesService(
    SalesDbContext salesDb,
    ICatalogReader catalog,
    ICustomerDirectory customerDirectory,
    IMediator mediator,
    IEventPublisher publisher,
    ILogger<SalesService> logger) : ISalesService
{
    private readonly SalesDbContext _salesDb = salesDb;
    private readonly ICatalogReader _catalog = catalog;
    private readonly ICustomerDirectory _customerDirectory = customerDirectory;
    private readonly IMediator _mediator = mediator;
    private readonly IEventPublisher _publisher = publisher;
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
            // Stage 31 Крок 4: catalog prices through the read contract — the
            // snapshot is the historical price fact (ADR 0004 §5).
            var prices = (await _catalog.GetItemsAsync(itemIds))
                .ToDictionary(i => i.Id, i => i.BasePrice);

            var missing = itemIds.Except(prices.Keys).ToList();
            if (missing.Count > 0)
            {
                throw new KeyNotFoundException(
                    $"Товари з Id={string.Join(",", missing)} не знайдено в каталозі.");
            }

            var subtotal = lines.Sum(l => l.Quantity * prices[l.ItemId]);

            // CRM is the pricing authority: the client sends only the customer id
            // and the points it wants to spend, never amounts. Step 4 extends the
            // quote with discounts and real redemption.
            var quote = await _customerDirectory.GetForOrderAsync(
                dto.CustomerId, subtotal, dto.RedeemPoints);

            var order = new Order
            {
                UserId = userId,
                CustomerId = quote.CustomerId,
                CustomerName = quote.CustomerName,
                CustomerPhone = quote.CustomerPhone,
                Subtotal = quote.Subtotal,
                DiscountPercent = quote.DiscountPercent,
                DiscountAmount = quote.DiscountAmount,
                PointsRedeemed = quote.PointsRedeemed,
                PointsDiscountAmount = quote.PointsDiscountAmount,
                TotalAmount = quote.TotalAmount,
                Status = OrderStatus.Pending,
                WarehouseId = dto.WarehouseId,
                // Stage 28 (Крок 5): optional delivery prefill; the ТТН created
                // later through ERP.Modules.Delivery may overwrite both.
                ShippingProviderId = dto.ShippingProviderId,
                DeliveryCost = dto.DeliveryCost ?? 0m,
            };

            foreach (var line in lines)
            {
                order.Items.Add(new OrderItem
                {
                    ItemId = line.ItemId,
                    Quantity = line.Quantity,
                    PriceAtSale = prices[line.ItemId],
                });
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

            // Stage 23 + 30 Крок 6: the order is committed, so publish the
            // post-commit facts through IEventPublisher (decision D1:
            // journaled in every mode). Delivery (and retries) happen in
            // OutboxProcessor; a failure to publish must not turn a
            // successful sale into a 500 — the invoice can be generated via
            // /sync. Both facts share the itemCodes snapshot. OrderSubmitted
            // is a bus-only fact (decision D3): the bridge maps it to nothing
            // until the Stage 33 reservation saga keys off it; the in-
            // transaction stock decrement rides OrderCreatedEvent above.
            try
            {
                var itemCodes = (await _catalog.GetItemsAsync(itemIds))
                    .ToDictionary(i => i.Id);

                List<OrderLineSnapshot> BuildLines() => order.Items.Select(i =>
                {
                    itemCodes.TryGetValue(i.ItemId, out var item);
                    return new OrderLineSnapshot
                    {
                        ItemId = i.ItemId,
                        Code = item?.Code ?? "—",
                        Name = item?.Name ?? "—",
                        Quantity = i.Quantity,
                        UnitPrice = i.PriceAtSale,
                    };
                }).ToList();

                var occurredAt = DateTime.UtcNow;

                await _publisher.PublishAsync(new OrderCommittedIntegrationEvent
                {
                    OrderId = order.Id,
                    UserId = order.UserId,
                    WarehouseId = dto.WarehouseId,
                    // Finance still stores a jsonb snapshot; build it from the
                    // order snapshot so Finance keeps working unchanged.
                    CustomerInfo = JsonSerializer.Serialize(new
                    {
                        name = order.CustomerName,
                        phone = order.CustomerPhone,
                    }),
                    CustomerId = order.CustomerId,
                    CustomerName = order.CustomerName,
                    CustomerPhone = order.CustomerPhone,
                    Subtotal = order.Subtotal,
                    DiscountPercent = order.DiscountPercent,
                    DiscountAmount = order.DiscountAmount,
                    PointsRedeemed = order.PointsRedeemed,
                    PointsDiscountAmount = order.PointsDiscountAmount,
                    TotalAmount = order.TotalAmount,
                    // The contract has no legacy CreatedAt: OccurredAt (the
                    // commit moment) lands sub-second after creation — the
                    // documented deviation from the Крок 5 review.
                    OccurredAt = occurredAt,
                    Items = BuildLines(),
                });

                await _publisher.PublishAsync(new OrderSubmittedIntegrationEvent
                {
                    OrderId = order.Id,
                    WarehouseId = dto.WarehouseId,
                    OccurredAt = occurredAt,
                    Items = BuildLines(),
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to publish post-commit order facts (OrderCommitted/OrderSubmitted) " +
                    "for order {OrderId}. Invoice can be generated via POST /api/finance/invoices/sync.",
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

    public async Task<IReadOnlyList<OrderDetailsDto>> GetOrdersAsync(int? customerId = null)
    {
        var query = _salesDb.Orders
            .AsNoTracking()
            .Include(o => o.Items)
            .AsQueryable();

        if (customerId.HasValue)
        {
            query = query.Where(o => o.CustomerId == customerId.Value);
        }

        var orders = await query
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
            var previousStatus = order.Status;
            order.Status = status;

            // Stage 28 Крок 4: the Shipped transition stamps the dispatch time.
            // A same-status PATCH is a no-op above, so the stamp can only land
            // once; the delivery sync never touches it (polls mirror delivery
            // fields only).
            if (status == OrderStatus.Shipped)
            {
                order.ShippedAt ??= DateTime.UtcNow;
            }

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

            // Stage 23 + 30 Крок 6: publish the post-commit cancellation fact
            // through IEventPublisher. WarehouseId/Items ride the contract for
            // the Крок 5 stock consumer; since Stage 31 Крок 3 the bridge also
            // maps them onto the legacy OrderCancelledCommittedEvent (the
            // Inventory fact cascade and the Analytics status projection read
            // them). The in-transaction OrderCancelledEvent above already
            // carries them for the rollback-coupled compensation.
            if (status == OrderStatus.Cancelled)
            {
                try
                {
                    await _publisher.PublishAsync(new OrderCancelledIntegrationEvent
                    {
                        OrderId = order.Id,
                        WarehouseId = order.WarehouseId!.Value,
                        WasPaid = wasPaid,
                        TotalAmount = order.TotalAmount,
                        OccurredAt = DateTime.UtcNow,
                        Items = order.Items.Select(i => new OrderLineSnapshot
                        {
                            ItemId = i.ItemId,
                            Quantity = i.Quantity,
                        }).ToList(),
                    });
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(
                        ex,
                        "Failed to publish OrderCancelledIntegrationEvent for order {OrderId}.",
                        order.Id);
                }
            }

            // Stage 21/23 + 30 Крок 6: CRM projects every transition (revenue,
            // points, RFM). Published for all statuses, not just cancellation;
            // a failure here must not turn a committed change into an HTTP 500.
            try
            {
                await _publisher.PublishAsync(new OrderStatusChangedIntegrationEvent
                {
                    OrderId = order.Id,
                    CustomerId = order.CustomerId,
                    OldStatus = previousStatus.ToString(),
                    NewStatus = status.ToString(),
                    TotalAmount = order.TotalAmount,
                    PointsRedeemed = order.PointsRedeemed,
                    OccurredAt = DateTime.UtcNow,
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Failed to publish OrderStatusChangedIntegrationEvent for order {OrderId}.",
                    order.Id);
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
    /// any stock movements. Stage 31 Крок 2 (ADR 0003): Sales-internal —
    /// the Finance invoice paid/voided events land through the Sales
    /// consumers (<c>SalesInvoicePaidConsumer</c>/<c>SalesInvoiceVoidedConsumer</c>),
    /// which call this method; a real change republishes
    /// <see cref="PaymentStatusChangedIntegrationEvent"/> for Analytics/CRM.
    /// </summary>
    public async Task<OrderDetailsDto> UpdateOrderPaymentStatusAsync(int id, PaymentStatus status)
    {
        var order = await _salesDb.Orders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення з Id={id} не знайдено.");

        if (order.PaymentStatus == status)
        {
            // Same status is a no-op (idempotent event redeliveries): no
            // write and no republish.
            return await GetOrderAsync(id);
        }

        if (!AllowedPaymentTransitions.TryGetValue(order.PaymentStatus, out var allowed)
            || !allowed.Contains(status))
        {
            throw new InvalidOperationException(
                $"Неможливо перевести статус оплати замовлення {id} " +
                $"з {order.PaymentStatus} у {status}.");
        }

        var previousPaymentStatus = order.PaymentStatus;
        order.PaymentStatus = status;
        await _salesDb.SaveChangesAsync();

        // Stage 31 Крок 2 (ADR 0003): the payment-status fact leaves as an
        // integration event (Analytics/CRM consume it; the InProcess bridge
        // maps it to nothing — bus-only). Post-commit best effort: a
        // publish failure must not turn the committed change into a 500.
        try
        {
            await _publisher.PublishAsync(new PaymentStatusChangedIntegrationEvent
            {
                OrderId = order.Id,
                CustomerId = order.CustomerId,
                OldPaymentStatus = previousPaymentStatus.ToString(),
                NewPaymentStatus = status.ToString(),
                OccurredAt = DateTime.UtcNow,
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to publish PaymentStatusChangedIntegrationEvent for order {OrderId}.",
                order.Id);
        }

        return await GetOrderAsync(id);
    }

    /// <summary>
    /// Stage 28: mirrors a shipment's delivery fields onto the order after a
    /// ТТН is created or its status is synced. Since Stage 31 Крок 4 the
    /// caller is the Sales-side mirror path — <c>SalesShipmentSyncedConsumer</c>
    /// on the bus or the bridge-delivered <c>ShipmentSyncedEventHandler</c>
    /// without one; the Delivery module never writes <c>sales."Orders"</c>
    /// directly and no longer references Sales. A null
    /// <paramref name="shippedAt"/> leaves the existing value untouched.
    /// </summary>
    public async Task UpdateOrderDeliveryAsync(
        int orderId,
        string? trackingNumber,
        int? shippingProviderId,
        decimal deliveryCost,
        DeliveryStatus deliveryStatus,
        DateTime? shippedAt)
    {
        var order = await _salesDb.Orders
            .FirstOrDefaultAsync(o => o.Id == orderId)
            ?? throw new KeyNotFoundException($"Замовлення з Id={orderId} не знайдено.");

        order.TrackingNumber = trackingNumber;
        order.ShippingProviderId = shippingProviderId;
        order.DeliveryCost = deliveryCost;
        order.DeliveryStatus = deliveryStatus;

        if (shippedAt.HasValue)
        {
            var value = shippedAt.Value;
            order.ShippedAt = value.Kind switch
            {
                DateTimeKind.Utc => value,
                DateTimeKind.Local => value.ToUniversalTime(),
                _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
            };
        }

        await _salesDb.SaveChangesAsync();
    }

    private async Task<IReadOnlyList<OrderDetailsDto>> ToDetailsAsync(IReadOnlyList<Order> orders)
    {
        var itemIds = orders.SelectMany(o => o.Items).Select(i => i.ItemId).Distinct().ToList();
        var items = (await _catalog.GetItemsAsync(itemIds)).ToDictionary(i => i.Id);

        return orders.Select(o => new OrderDetailsDto
        {
            Id = o.Id,
            UserId = o.UserId,
            Status = o.Status,
            PaymentStatus = o.PaymentStatus,
            TotalAmount = o.TotalAmount,
            CreatedAt = o.CreatedAt,
            CustomerId = o.CustomerId,
            CustomerName = o.CustomerName,
            CustomerPhone = o.CustomerPhone,
            Subtotal = o.Subtotal,
            DiscountPercent = o.DiscountPercent,
            DiscountAmount = o.DiscountAmount,
            PointsRedeemed = o.PointsRedeemed,
            PointsDiscountAmount = o.PointsDiscountAmount,
            RefundRequired = o.RefundRequired,
            TrackingNumber = o.TrackingNumber,
            ShippingProviderId = o.ShippingProviderId,
            ShippedAt = o.ShippedAt,
            DeliveryCost = o.DeliveryCost,
            DeliveryStatus = o.DeliveryStatus,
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
