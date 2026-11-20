using ERP.Core.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Entities;
using ERP.Modules.Purchasing.Enums;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.Purchasing.Services;

/// <summary>
/// Reorder points and automatic Draft orders (Stage 20.5).
/// Stock is read from inventory.Stocks (the same read model Analytics uses) —
/// Purchasing never writes to Inventory. Cross-schema ids stay logical.
/// </summary>
public class ReorderService(
    PurchasingDbContext purchasingDb,
    InventoryDbContext inventoryDb,
    CoreDbContext coreDb,
    IPurchaseOrderService purchaseOrders) : IReorderService
{
    private readonly PurchasingDbContext _purchasingDb = purchasingDb;
    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly CoreDbContext _coreDb = coreDb;
    private readonly IPurchaseOrderService _purchaseOrders = purchaseOrders;

    // Reasons are plain strings: the UI renders them as-is and a numeric enum
    // would need a translation layer (no global JsonStringEnumConverter).
    private const string SkipSufficientStock = "Достатньо на складі";
    private const string SkipNoPrice = "Немає прайсу";
    private const string SkipOpenOrder = "Вже є відкрите замовлення";
    private const string AutoReorderNotes = "Автоматично створено правилом поповнення запасів.";

    public async Task<IReadOnlyList<ReorderRuleDto>> GetRulesAsync(ReorderRuleQuery query)
    {
        var filtered = _purchasingDb.ReorderRules.AsNoTracking();

        if (query.Active.HasValue)
        {
            filtered = filtered.Where(r => r.IsActive == query.Active.Value);
        }
        if (query.WarehouseId.HasValue)
        {
            filtered = filtered.Where(r => r.WarehouseId == query.WarehouseId.Value);
        }
        if (query.SupplierId.HasValue)
        {
            filtered = filtered.Where(r => r.SupplierId == query.SupplierId.Value);
        }

        var rules = await filtered
            .OrderBy(r => r.WarehouseId)
            .ThenBy(r => r.ItemId)
            .ToListAsync();

        return await BuildRuleDtosAsync(rules);
    }

    public async Task<ReorderRuleDto> CreateRuleAsync(SaveReorderRuleDto dto)
    {
        await EnsureRuleTargetsAsync(dto);

        if (await _purchasingDb.ReorderRules.AnyAsync(r =>
                r.WarehouseId == dto.WarehouseId && r.ItemId == dto.ItemId))
        {
            // The unique (WarehouseId, ItemId) index also covers deactivated
            // rules, so the pair can never be inserted twice.
            throw new InvalidOperationException(
                "Правило для цієї пари склад/товар уже існує. " +
                "Оновіть наявне правило, щоб змінити поріг або повторно активувати його.");
        }

        var rule = new ReorderRule
        {
            WarehouseId = dto.WarehouseId,
            ItemId = dto.ItemId,
            SupplierId = dto.SupplierId,
            MinQuantity = dto.MinQuantity,
            TargetQuantity = dto.TargetQuantity,
            IsActive = dto.IsActive,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        _purchasingDb.ReorderRules.Add(rule);
        await _purchasingDb.SaveChangesAsync();

        return (await BuildRuleDtosAsync([rule])).Single();
    }

    public async Task<ReorderRuleDto> UpdateRuleAsync(int id, SaveReorderRuleDto dto)
    {
        var rule = await _purchasingDb.ReorderRules
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new KeyNotFoundException($"Правило поповнення з Id={id} не знайдено.");

        await EnsureRuleTargetsAsync(dto);

        if (await _purchasingDb.ReorderRules.AnyAsync(r =>
                r.WarehouseId == dto.WarehouseId && r.ItemId == dto.ItemId && r.Id != id))
        {
            throw new InvalidOperationException(
                "Правило для цієї пари склад/товар уже існує.");
        }

        rule.WarehouseId = dto.WarehouseId;
        rule.ItemId = dto.ItemId;
        rule.SupplierId = dto.SupplierId;
        rule.MinQuantity = dto.MinQuantity;
        rule.TargetQuantity = dto.TargetQuantity;
        rule.IsActive = dto.IsActive;
        rule.UpdatedAt = DateTime.UtcNow;

        await _purchasingDb.SaveChangesAsync();

        return (await BuildRuleDtosAsync([rule])).Single();
    }

    public async Task DeactivateRuleAsync(int id)
    {
        var rule = await _purchasingDb.ReorderRules
            .FirstOrDefaultAsync(r => r.Id == id)
            ?? throw new KeyNotFoundException($"Правило поповнення з Id={id} не знайдено.");

        rule.IsActive = false;
        rule.UpdatedAt = DateTime.UtcNow;
        await _purchasingDb.SaveChangesAsync();
    }

    public async Task<IReadOnlyList<ReorderSuggestionDto>> GetSuggestionsAsync()
    {
        var contexts = await LoadActiveContextsAsync();
        return contexts.Select(ToSuggestion).ToList();
    }

    public async Task<ReorderGenerationResultDto> GenerateDraftsAsync(string actor)
    {
        var contexts = await LoadActiveContextsAsync();
        var result = new ReorderGenerationResultDto { GeneratedAt = DateTime.UtcNow };

        var candidates = new List<RuleContext>();
        foreach (var context in contexts)
        {
            var suggestion = ToSuggestion(context);
            if (suggestion.CanGenerate)
            {
                candidates.Add(context);
                continue;
            }

            // Only rules that actually breached their threshold are reported:
            // healthy rules are simply not candidates for generation.
            if (context.CurrentQuantity > context.Rule.MinQuantity)
            {
                continue;
            }

            result.SkippedItems.Add(new ReorderSkippedItemDto
            {
                RuleId = context.Rule.Id,
                WarehouseId = context.Rule.WarehouseId,
                WarehouseName = context.WarehouseName,
                ItemId = context.Rule.ItemId,
                ItemCode = context.ItemCode,
                ItemName = context.ItemName,
                Reason = suggestion.SkipReason ?? SkipSufficientStock,
            });
        }

        if (candidates.Count == 0)
        {
            return result;
        }

        // One Purchasing transaction for the whole run: every draft is created
        // or none is. CreateOrderAsync joins this ambient transaction.
        await using var transaction = await _purchasingDb.Database.BeginTransactionAsync();
        try
        {
            var groups = candidates
                .GroupBy(c => (c.Rule.SupplierId, c.Rule.WarehouseId))
                .OrderBy(g => g.Key.WarehouseId)
                .ThenBy(g => g.Key.SupplierId);

            foreach (var group in groups)
            {
                var first = group.First();
                var request = new CreatePurchaseOrderDto
                {
                    SupplierId = first.Rule.SupplierId,
                    WarehouseId = first.Rule.WarehouseId,
                    Notes = AutoReorderNotes,
                    Items = group.Select(c => new CreatePurchaseOrderItemDto
                    {
                        ItemId = c.Rule.ItemId,
                        Quantity = Math.Max(
                            c.Rule.TargetQuantity - c.CurrentQuantity,
                            c.Price!.MinOrderQuantity),
                        UnitCost = c.Price.UnitCost,
                    }).ToList(),
                };

                var order = await _purchaseOrders.CreateOrderAsync(
                    request, actor, PurchaseOrderSource.AutoReorder);

                result.CreatedOrders.Add(new ReorderGeneratedOrderDto
                {
                    Id = order.Id,
                    Number = order.Number,
                    SupplierId = order.SupplierId,
                    SupplierName = order.SupplierName,
                    WarehouseId = order.WarehouseId,
                    WarehouseName = first.WarehouseName,
                    ItemCount = order.Items.Count,
                    TotalAmount = order.TotalAmount,
                    Currency = order.Currency,
                });
            }

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }

        return result;
    }

    private async Task<List<ReorderRuleDto>> BuildRuleDtosAsync(IReadOnlyCollection<ReorderRule> rules)
    {
        if (rules.Count == 0)
        {
            return [];
        }

        var warehouseIds = rules.Select(r => r.WarehouseId).Distinct().ToList();
        var itemIds = rules.Select(r => r.ItemId).Distinct().ToList();
        var supplierIds = rules.Select(r => r.SupplierId).Distinct().ToList();

        var warehouses = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.Name);

        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Code, i.Name })
            .ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name));

        var suppliers = await _purchasingDb.Suppliers
            .AsNoTracking()
            .Where(s => supplierIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id, s => s.Name);

        return rules.Select(rule =>
        {
            warehouses.TryGetValue(rule.WarehouseId, out var warehouseName);
            items.TryGetValue(rule.ItemId, out var item);
            suppliers.TryGetValue(rule.SupplierId, out var supplierName);

            return new ReorderRuleDto
            {
                Id = rule.Id,
                WarehouseId = rule.WarehouseId,
                WarehouseName = warehouseName ?? "—",
                ItemId = rule.ItemId,
                ItemCode = item.Code ?? "—",
                ItemName = item.Name ?? "—",
                SupplierId = rule.SupplierId,
                SupplierName = supplierName ?? "—",
                MinQuantity = rule.MinQuantity,
                TargetQuantity = rule.TargetQuantity,
                IsActive = rule.IsActive,
                CreatedAt = rule.CreatedAt,
                UpdatedAt = rule.UpdatedAt,
            };
        }).ToList();
    }

    /// <summary>
    /// Loads every active rule together with the read-only data needed to
    /// evaluate it: stock, active price, supplier and open-order state.
    /// Batch queries keep this O(1) in round-trips regardless of rule count.
    /// </summary>
    private async Task<List<RuleContext>> LoadActiveContextsAsync()
    {
        var rules = await _purchasingDb.ReorderRules
            .AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.WarehouseId)
            .ThenBy(r => r.ItemId)
            .ToListAsync();

        if (rules.Count == 0)
        {
            return [];
        }

        var warehouseIds = rules.Select(r => r.WarehouseId).Distinct().ToList();
        var itemIds = rules.Select(r => r.ItemId).Distinct().ToList();
        var supplierIds = rules.Select(r => r.SupplierId).Distinct().ToList();

        var warehouses = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.Name);

        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Code, i.Name })
            .ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name));

        var suppliers = await _purchasingDb.Suppliers
            .AsNoTracking()
            .Where(s => supplierIds.Contains(s.Id))
            .ToDictionaryAsync(s => s.Id);

        // Only active price rows count: deactivating a supplier retires its
        // prices, so an inactive supplier simply has no usable price.
        var prices = await _purchasingDb.SupplierItems
            .AsNoTracking()
            .Where(p => p.IsActive
                && supplierIds.Contains(p.SupplierId)
                && itemIds.Contains(p.ItemId))
            .ToDictionaryAsync(p => (p.SupplierId, p.ItemId));

        var stockRows = await _inventoryDb.Stocks
            .AsNoTracking()
            .Where(s => warehouseIds.Contains(s.WarehouseId) && itemIds.Contains(s.ItemId))
            .ToDictionaryAsync(s => (s.WarehouseId, s.ItemId), s => s.Quantity);

        // A Draft/Ordered line for the same (warehouse, item) blocks a new draft.
        var openPairs = await _purchasingDb.PurchaseOrderItems
            .AsNoTracking()
            .Where(i => (i.PurchaseOrder!.Status == PurchaseOrderStatus.Draft
                      || i.PurchaseOrder.Status == PurchaseOrderStatus.Ordered)
                && warehouseIds.Contains(i.PurchaseOrder.WarehouseId)
                && itemIds.Contains(i.ItemId))
            .Select(i => new { i.PurchaseOrder!.WarehouseId, i.ItemId })
            .Distinct()
            .ToListAsync();
        var openSet = openPairs
            .Select(p => (p.WarehouseId, p.ItemId))
            .ToHashSet();

        return rules.Select(rule =>
        {
            warehouses.TryGetValue(rule.WarehouseId, out var warehouseName);
            items.TryGetValue(rule.ItemId, out var item);
            suppliers.TryGetValue(rule.SupplierId, out var supplier);

            SupplierItem? price = null;
            if (supplier is { IsActive: true }
                && prices.TryGetValue((rule.SupplierId, rule.ItemId), out var foundPrice))
            {
                price = foundPrice;
            }

            stockRows.TryGetValue((rule.WarehouseId, rule.ItemId), out var currentQuantity);

            return new RuleContext(
                rule,
                warehouseName ?? "—",
                item.Code ?? "—",
                item.Name ?? "—",
                supplier?.Name ?? "—",
                currentQuantity,
                price,
                openSet.Contains((rule.WarehouseId, rule.ItemId)));
        }).ToList();
    }

    private static ReorderSuggestionDto ToSuggestion(RuleContext context)
    {
        var rule = context.Rule;
        string? skipReason = null;
        var suggested = 0;

        if (context.CurrentQuantity > rule.MinQuantity)
        {
            skipReason = SkipSufficientStock;
        }
        else if (context.Price is null)
        {
            skipReason = SkipNoPrice;
        }
        else if (context.HasOpenOrder)
        {
            skipReason = SkipOpenOrder;
        }
        else
        {
            // Top up to the target, but never below the supplier's minimum
            // order quantity.
            suggested = Math.Max(
                rule.TargetQuantity - context.CurrentQuantity,
                context.Price.MinOrderQuantity);

            if (suggested <= 0)
            {
                skipReason = SkipSufficientStock;
                suggested = 0;
            }
        }

        return new ReorderSuggestionDto
        {
            RuleId = rule.Id,
            WarehouseId = rule.WarehouseId,
            WarehouseName = context.WarehouseName,
            ItemId = rule.ItemId,
            ItemCode = context.ItemCode,
            ItemName = context.ItemName,
            SupplierId = rule.SupplierId,
            SupplierName = context.SupplierName,
            CurrentQuantity = context.CurrentQuantity,
            MinQuantity = rule.MinQuantity,
            TargetQuantity = rule.TargetQuantity,
            SuggestedQuantity = suggested,
            UnitCost = context.Price?.UnitCost,
            Currency = context.Price?.Currency,
            CanGenerate = skipReason is null,
            SkipReason = skipReason,
        };
    }

    /// <summary>
    /// Warehouse and item must exist; the supplier must exist and be active.
    /// </summary>
    private async Task EnsureRuleTargetsAsync(SaveReorderRuleDto dto)
    {
        var warehouseExists = await _inventoryDb.Warehouses.AnyAsync(w => w.Id == dto.WarehouseId);
        if (!warehouseExists)
        {
            throw new KeyNotFoundException($"Склад з Id={dto.WarehouseId} не знайдено.");
        }

        var itemExists = await _coreDb.Items.AnyAsync(i => i.Id == dto.ItemId);
        if (!itemExists)
        {
            throw new KeyNotFoundException($"Товар з Id={dto.ItemId} не знайдено в каталозі.");
        }

        var supplier = await _purchasingDb.Suppliers
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == dto.SupplierId)
            ?? throw new KeyNotFoundException($"Постачальника з Id={dto.SupplierId} не знайдено.");

        if (!supplier.IsActive)
        {
            throw new InvalidOperationException(
                "Неактивний постачальник не може використовуватися в правилі поповнення.");
        }
    }

    private sealed record RuleContext(
        ReorderRule Rule,
        string WarehouseName,
        string ItemCode,
        string ItemName,
        string SupplierName,
        int CurrentQuantity,
        SupplierItem? Price,
        bool HasOpenOrder);
}
