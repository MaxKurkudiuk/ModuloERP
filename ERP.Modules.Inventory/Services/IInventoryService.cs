using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;

namespace ERP.Modules.Inventory.Services;

public interface IInventoryService
{
    Task<IReadOnlyList<WarehouseDto>> GetWarehousesAsync();
    Task<WarehouseDto> GetWarehouseAsync(int id);
    Task<WarehouseDto> CreateWarehouseAsync(Warehouse warehouse);
    Task<WarehouseDto> UpdateWarehouseAsync(int id, UpdateWarehouseDto dto);
    Task DeleteWarehouseAsync(int id);
    Task<IReadOnlyList<StockDto>> GetStocksByWarehouseAsync(int warehouseId);
    Task<PagedResult<StockMovementDto>> GetMovementsAsync(StockMovementQuery query);
    Task<StockDto> AdjustStockAsync(AdjustStockDto dto, string createdBy);
    Task<StockDto> TransferStockAsync(TransferStockDto dto, string createdBy);
}
