using ERP.Modules.Inventory.DTOs;

namespace ERP.Modules.Inventory.Services;

public interface IInventoryService
{
    Task<IReadOnlyList<StockDto>> GetStocksByWarehouseAsync(int warehouseId);
    Task<StockDto> AdjustStockAsync(AdjustStockDto dto);
}
