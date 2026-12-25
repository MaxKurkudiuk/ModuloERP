namespace ERP.Contracts.Inventory;

/// <summary>
/// Absolute stock quantity at one (warehouse, item) pair for cross-module
/// readers (Stage 31 Крок 4): reorder suggestions compare it against the
/// rule's Min/Target quantities. A missing row means no stock row exists —
/// consumers treat it as zero. Additive evolution per ADR 0004 §1.
/// </summary>
/// <param name="WarehouseId">Inventory warehouse id.</param>
/// <param name="ItemId">Catalog item id.</param>
/// <param name="Quantity">Absolute on-hand quantity at read time.</param>
public sealed record StockSnapshot(int WarehouseId, int ItemId, int Quantity);