using ERP.Modules.Inventory.DTOs;

namespace ERP.Services.Inventory.Services;

/// <summary>
/// Stage 32 Крок 2: the Inventory service owns its stock read side. Before the
/// extraction these GETs were served by the Analytics read models through
/// MediatR; the service now queries <c>InventoryDbContext</c> directly with the
/// same filters, ordering, paging clamps and JSON shapes (Inventory-owned
/// DTOs are wire-identical to the retired Analytics mirrors).
/// </summary>
public interface IStockReadService
{
    Task<IReadOnlyList<StockDto>> GetStockLevelsAsync(
        int warehouseId, CancellationToken cancellationToken = default);

    Task<PagedResult<StockMovementDto>> GetMovementsAsync(
        StockMovementQuery query, CancellationToken cancellationToken = default);
}