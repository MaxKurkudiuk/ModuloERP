namespace ERP.Contracts.Inventory;

/// <summary>
/// Warehouse reference data for cross-module readers (Stage 31 Крок 4):
/// Purchasing displays warehouse names on reorder rules/suggestions and
/// validates warehouse existence. Additive evolution per ADR 0004 §1.
/// </summary>
/// <param name="WarehouseId">Inventory warehouse id (<c>inventory."Warehouses".Id</c>).</param>
/// <param name="Name">Display name.</param>
public sealed record WarehouseSnapshot(int WarehouseId, string Name);