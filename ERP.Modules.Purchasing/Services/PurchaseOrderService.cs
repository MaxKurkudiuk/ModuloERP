using ERP.Contracts.Core;
using ERP.Contracts.Inventory;
using ERP.Contracts.Purchasing;
using ERP.Core.Exceptions;
using ERP.Core.Messaging;
using ERP.Core.Services;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Entities;
using ERP.Modules.Purchasing.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace ERP.Modules.Purchasing.Services;

/// <summary>
/// Purchase orders (Stage 20). Cross-schema references stay logical: the
/// supplier lives in this schema, the warehouse in Inventory and items in Core.
/// Both are only read here — Purchasing never writes to those schemas. Stage 31
/// Крок 4: both reads go through contracts (<see cref="ICatalogReader"/>,
/// <see cref="IInventoryReader"/>).
/// </summary>
public class PurchaseOrderService(
    PurchasingDbContext purchasingDb,
    ICatalogReader catalog,
    IInventoryReader inventory,
    IEventPublisher publisher,
    ILogger<PurchaseOrderService> logger) : IPurchaseOrderService
{
    private readonly PurchasingDbContext _purchasingDb = purchasingDb;
    private readonly ICatalogReader _catalog = catalog;
    private readonly IInventoryReader _inventory = inventory;
    private readonly IEventPublisher _publisher = publisher;
    private readonly ILogger<PurchaseOrderService> _logger = logger;

    // Allowed transitions (terminal: Received, Cancelled).
    // Repeating the current status is handled as an idempotent no-op.
    private static readonly IReadOnlyDictionary<PurchaseOrderStatus, PurchaseOrderStatus[]> AllowedTransitions =
        new Dictionary<PurchaseOrderStatus, PurchaseOrderStatus[]>
        {
            [PurchaseOrderStatus.Draft] = [PurchaseOrderStatus.Ordered, PurchaseOrderStatus.Cancelled],
            [PurchaseOrderStatus.Ordered] = [PurchaseOrderStatus.Received, PurchaseOrderStatus.Cancelled],
            [PurchaseOrderStatus.Received] = [],
            [PurchaseOrderStatus.Cancelled] = [],
        };

    public async Task<PagedResult<PurchaseOrderDto>> GetOrdersAsync(PurchaseOrderQuery query)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = Math.Clamp(query.PageSize, 1, 100);

        var filtered = _purchasingDb.PurchaseOrders.AsNoTracking();

        if (query.Status.HasValue)
        {
            filtered = filtered.Where(o => o.Status == query.Status.Value);
        }
        if (query.SupplierId.HasValue)
        {
            filtered = filtered.Where(o => o.SupplierId == query.SupplierId.Value);
        }
        if (query.WarehouseId.HasValue)
        {
            filtered = filtered.Where(o => o.WarehouseId == query.WarehouseId.Value);
        }
        if (query.FromDate.HasValue)
        {
            filtered = filtered.Where(o => o.CreatedAt >= EnsureUtc(query.FromDate.Value));
        }
        if (query.ToDate.HasValue)
        {
            filtered = filtered.Where(o => o.CreatedAt <= EnsureUtc(query.ToDate.Value));
        }

        var total = await filtered.CountAsync();

        var items = await filtered
            .OrderByDescending(o => o.CreatedAt)
            .ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(o => new PurchaseOrderDto
            {
                Id = o.Id,
                Number = o.Number,
                SupplierId = o.SupplierId,
                SupplierName = o.SupplierName,
                WarehouseId = o.WarehouseId,
                Status = o.Status,
                Source = o.Source,
                Currency = o.Currency,
                Subtotal = o.Subtotal,
                TotalAmount = o.TotalAmount,
                ExpectedDeliveryDate = o.ExpectedDeliveryDate,
                ItemCount = o.Items.Count,
                CreatedAt = o.CreatedAt,
                OrderedAt = o.OrderedAt,
                ReceivedAt = o.ReceivedAt,
                CancelledAt = o.CancelledAt,
            })
            .ToListAsync();

        return new PagedResult<PurchaseOrderDto>
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<PurchaseOrderDetailsDto> GetOrderAsync(int id)
    {
        var order = await _purchasingDb.PurchaseOrders
            .AsNoTracking()
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення на закупівлю з Id={id} не знайдено.");

        return ToDetails(order);
    }

    public async Task<PurchaseOrderDetailsDto> CreateOrderAsync(
        CreatePurchaseOrderDto dto, string createdBy, PurchaseOrderSource source)
    {
        var supplier = await GetActiveSupplierAsync(dto.SupplierId);
        await EnsureWarehouseExistsAsync(dto.WarehouseId);

        var lines = await BuildLinesAsync(supplier, dto.Items);

        var order = new PurchaseOrder
        {
            // Unique placeholder until the identity value is known; replaced with
            // PO-{yyyy}-{id:D6} right after the insert, inside the same transaction.
            Number = NewTemporaryNumber(),
            SupplierId = supplier.Id,
            SupplierName = supplier.Name,
            WarehouseId = dto.WarehouseId,
            Status = PurchaseOrderStatus.Draft,
            Source = source,
            Currency = supplier.Currency,
            ExpectedDeliveryDate = dto.ExpectedDeliveryDate,
            Notes = dto.Notes.Trim(),
            CreatedBy = NormalizeActor(createdBy),
            CreatedAt = DateTime.UtcNow,
        };
        order.Items.AddRange(lines);
        order.Subtotal = order.TotalAmount = lines.Sum(l => l.LineTotal);

        // A reorder run wraps several orders in one transaction: join the
        // ambient transaction instead of starting a nested one.
        IDbContextTransaction? transaction = null;
        if (_purchasingDb.Database.CurrentTransaction is null)
        {
            transaction = await _purchasingDb.Database.BeginTransactionAsync();
        }

        try
        {
            _purchasingDb.PurchaseOrders.Add(order);
            await _purchasingDb.SaveChangesAsync();

            order.Number = $"PO-{order.CreatedAt:yyyy}-{order.Id:D6}";
            await _purchasingDb.SaveChangesAsync();

            if (transaction is not null)
            {
                await transaction.CommitAsync();
            }
        }
        catch
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync();
            }
            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }

        return await GetOrderAsync(order.Id);
    }

    public async Task<PurchaseOrderDetailsDto> UpdateOrderAsync(int id, CreatePurchaseOrderDto dto)
    {
        var order = await _purchasingDb.PurchaseOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення на закупівлю з Id={id} не знайдено.");

        if (order.Status != PurchaseOrderStatus.Draft)
        {
            throw new InvalidOperationException(
                $"Редагувати можна лише чернетку замовлення (поточний статус: {order.Status}).");
        }

        var supplier = await GetActiveSupplierAsync(dto.SupplierId);
        await EnsureWarehouseExistsAsync(dto.WarehouseId);

        var lines = await BuildLinesAsync(supplier, dto.Items);

        // Draft lines are replaceable: drop the old set and insert the new one.
        _purchasingDb.PurchaseOrderItems.RemoveRange(order.Items);
        order.Items.Clear();
        order.Items.AddRange(lines);

        order.SupplierId = supplier.Id;
        order.SupplierName = supplier.Name;
        order.WarehouseId = dto.WarehouseId;
        order.Currency = supplier.Currency;
        order.ExpectedDeliveryDate = dto.ExpectedDeliveryDate;
        order.Notes = dto.Notes.Trim();
        order.Subtotal = order.TotalAmount = lines.Sum(l => l.LineTotal);

        await _purchasingDb.SaveChangesAsync();

        return await GetOrderAsync(id);
    }

    public Task<PurchaseOrderDetailsDto> MarkOrderedAsync(int id)
        => TransitionAsync(id, PurchaseOrderStatus.Ordered);

    public Task<PurchaseOrderDetailsDto> CancelOrderAsync(int id)
        => TransitionAsync(id, PurchaseOrderStatus.Cancelled);

    public async Task<PurchaseOrderDetailsDto> ReceiveOrderAsync(int id, string receivedBy)
    {
        var order = await _purchasingDb.PurchaseOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення на закупівлю з Id={id} не знайдено.");

        // Same status is an idempotent no-op: the receipt was already posted.
        // Use /repost to publish the event again explicitly.
        if (order.Status == PurchaseOrderStatus.Received)
        {
            return await GetOrderAsync(id);
        }

        if (order.Status != PurchaseOrderStatus.Ordered)
        {
            throw new InvalidOrderStatusTransitionException(
                order.Status.ToString(), PurchaseOrderStatus.Received.ToString());
        }

        var receivedAt = DateTime.UtcNow;
        order.Status = PurchaseOrderStatus.Received;
        order.ReceivedAt = receivedAt;
        await _purchasingDb.SaveChangesAsync();

        // Post-commit publish: a failing Inventory handler must not turn the
        // receipt into an HTTP 500. The receipt stays committed and /repost
        // repairs a missing posting.
        await PublishReceivedAsync(order, receivedAt, receivedBy);

        return await GetOrderAsync(id);
    }

    public async Task<PurchaseOrderDetailsDto> RepostAsync(int id, string receivedBy)
    {
        var order = await _purchasingDb.PurchaseOrders
            .Include(o => o.Items)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення на закупівлю з Id={id} не знайдено.");

        if (order.Status != PurchaseOrderStatus.Received)
        {
            throw new InvalidOperationException(
                "Повторно провести можна лише отримане замовлення.");
        }

        await PublishReceivedAsync(order, order.ReceivedAt ?? DateTime.UtcNow, receivedBy);

        return await GetOrderAsync(id);
    }

    // Stage 20 + 30 Крок 6: the contract is journaled through IEventPublisher
    // (decision D1); OccurredAt carries the receipt moment the legacy
    // ReceivedAt used to name.
    private async Task PublishReceivedAsync(PurchaseOrder order, DateTime receivedAt, string receivedBy)
    {
        try
        {
            await _publisher.PublishAsync(new PurchaseOrderReceivedIntegrationEvent
            {
                PurchaseOrderId = order.Id,
                Number = order.Number,
                WarehouseId = order.WarehouseId,
                ReceivedBy = NormalizeActor(receivedBy),
                OccurredAt = receivedAt,
                Items = order.Items.Select(i => new PurchaseOrderReceivedItem
                {
                    ItemId = i.ItemId,
                    Quantity = i.Quantity,
                    UnitCost = i.UnitCost,
                    Currency = order.Currency,
                }).ToList(),
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to publish PurchaseOrderReceivedIntegrationEvent for {Number}. " +
                "Stock can be posted via POST /api/purchasing/orders/{OrderId}/repost.",
                order.Number,
                order.Id);
        }
    }

    private async Task<PurchaseOrderDetailsDto> TransitionAsync(int id, PurchaseOrderStatus target)
    {
        var order = await _purchasingDb.PurchaseOrders
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw new KeyNotFoundException($"Замовлення на закупівлю з Id={id} не знайдено.");

        // Same status is an idempotent no-op (safe retries).
        if (order.Status == target)
        {
            return await GetOrderAsync(id);
        }

        if (!AllowedTransitions.TryGetValue(order.Status, out var allowed)
            || !allowed.Contains(target))
        {
            // Mapped to 409 Conflict by the API middleware.
            throw new InvalidOrderStatusTransitionException(
                order.Status.ToString(), target.ToString());
        }

        var now = DateTime.UtcNow;
        order.Status = target;
        switch (target)
        {
            case PurchaseOrderStatus.Ordered:
                order.OrderedAt = now;
                break;
            case PurchaseOrderStatus.Received:
                order.ReceivedAt = now;
                break;
            case PurchaseOrderStatus.Cancelled:
                order.CancelledAt = now;
                break;
        }

        await _purchasingDb.SaveChangesAsync();

        return await GetOrderAsync(id);
    }

    private async Task<Supplier> GetActiveSupplierAsync(int supplierId)
    {
        var supplier = await _purchasingDb.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == supplierId)
            ?? throw new KeyNotFoundException($"Постачальника з Id={supplierId} не знайдено.");

        if (!supplier.IsActive)
        {
            throw new InvalidOperationException(
                "Неактивний постачальник не може використовуватися для замовлення.");
        }

        return supplier;
    }

    private async Task EnsureWarehouseExistsAsync(int warehouseId)
    {
        // Stage 31 Крок 4: existence through the read contract — an absent
        // snapshot is the same "not found" the direct query produced.
        var exists = (await _inventory.GetWarehousesAsync([warehouseId])).Count > 0;
        if (!exists)
        {
            throw new KeyNotFoundException($"Склад з Id={warehouseId} не знайдено.");
        }
    }

    /// <summary>
    /// Validates items against the catalog (Stage 31 Крок 4: through
    /// <see cref="ICatalogReader"/>), groups duplicate ItemIds (summing quantity)
    /// and resolves unit costs: explicit request cost wins; otherwise the active
    /// supplier price is used; with neither, the order is rejected.
    /// </summary>
    private async Task<List<PurchaseOrderItem>> BuildLinesAsync(
        Supplier supplier, IReadOnlyList<CreatePurchaseOrderItemDto> items)
    {
        if (items.Count == 0)
        {
            throw new InvalidOperationException("Замовлення має містити хоча б одну позицію.");
        }

        var grouped = items
            .GroupBy(i => i.ItemId)
            .Select(g => new
            {
                ItemId = g.Key,
                Quantity = g.Sum(i => i.Quantity),
                Costs = g.Where(i => i.UnitCost.HasValue)
                    .Select(i => i.UnitCost!.Value)
                    .Distinct()
                    .ToList(),
            })
            .ToList();

        var itemIds = grouped.Select(g => g.ItemId).ToList();

        var catalogItems = (await _catalog.GetItemsAsync(itemIds)).ToDictionary(i => i.Id);

        var missing = itemIds.Except(catalogItems.Keys).ToList();
        if (missing.Count > 0)
        {
            throw new KeyNotFoundException(
                $"Товари з Id={string.Join(",", missing)} не знайдено в каталозі.");
        }

        var prices = await _purchasingDb.SupplierItems
            .AsNoTracking()
            .Where(p => p.SupplierId == supplier.Id && p.IsActive && itemIds.Contains(p.ItemId))
            .ToDictionaryAsync(p => p.ItemId, p => p.UnitCost);

        var lines = new List<PurchaseOrderItem>(grouped.Count);
        foreach (var group in grouped)
        {
            if (group.Quantity <= 0)
            {
                throw new InvalidOperationException(
                    $"Кількість товару Id={group.ItemId} має бути більше 0.");
            }

            if (group.Costs.Count > 1)
            {
                throw new InvalidOperationException(
                    $"Для товару Id={group.ItemId} вказано різні ціни в дублікатах позицій.");
            }

            decimal unitCost;
            if (group.Costs.Count == 1)
            {
                unitCost = group.Costs[0];
            }
            else if (prices.TryGetValue(group.ItemId, out var price))
            {
                unitCost = price;
            }
            else
            {
                throw new InvalidOperationException(
                    $"Для товару Id={group.ItemId} немає активної ціни в прайсі постачальника; " +
                    "вкажіть ціну вручну.");
            }

            if (unitCost < 0)
            {
                throw new InvalidOperationException(
                    $"Ціна товару Id={group.ItemId} не може бути від'ємною.");
            }

            var item = catalogItems[group.ItemId];
            lines.Add(new PurchaseOrderItem
            {
                ItemId = group.ItemId,
                ItemCode = item.Code,
                ItemName = item.Name,
                Quantity = group.Quantity,
                UnitCost = unitCost,
                LineTotal = group.Quantity * unitCost,
            });
        }

        return lines;
    }

    private static PurchaseOrderDetailsDto ToDetails(PurchaseOrder order) => new()
    {
        Id = order.Id,
        Number = order.Number,
        SupplierId = order.SupplierId,
        SupplierName = order.SupplierName,
        WarehouseId = order.WarehouseId,
        Status = order.Status,
        Source = order.Source,
        Currency = order.Currency,
        Subtotal = order.Subtotal,
        TotalAmount = order.TotalAmount,
        ExpectedDeliveryDate = order.ExpectedDeliveryDate,
        Notes = order.Notes,
        CreatedBy = order.CreatedBy,
        CreatedAt = order.CreatedAt,
        OrderedAt = order.OrderedAt,
        ReceivedAt = order.ReceivedAt,
        CancelledAt = order.CancelledAt,
        Items = order.Items
            .OrderBy(i => i.Id)
            .Select(i => new PurchaseOrderItemDto
            {
                Id = i.Id,
                ItemId = i.ItemId,
                ItemCode = i.ItemCode,
                ItemName = i.ItemName,
                Quantity = i.Quantity,
                UnitCost = i.UnitCost,
                LineTotal = i.LineTotal,
            })
            .ToList(),
    };

    // "TMP-" + 16 hex chars = 20 chars, the column limit. Always unique.
    private static string NewTemporaryNumber() => $"TMP-{Guid.NewGuid():N}"[..20];

    private static string NormalizeActor(string? createdBy)
        => string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy.Trim();

    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };
}
