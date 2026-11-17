using ERP.Modules.Purchasing.DTOs;

namespace ERP.Modules.Purchasing.Services;

public interface ISupplierService
{
    Task<PagedResult<SupplierDto>> GetSuppliersAsync(SupplierQuery query);
    Task<SupplierDetailsDto?> GetSupplierAsync(int id);
    Task<SupplierDto> CreateSupplierAsync(SaveSupplierDto dto);
    Task<SupplierDto> UpdateSupplierAsync(int id, SaveSupplierDto dto);
    Task DeactivateSupplierAsync(int id);

    Task<IReadOnlyList<SupplierItemDto>> GetSupplierItemsAsync(int supplierId);
    Task<SupplierItemDto> UpsertSupplierItemAsync(int supplierId, int itemId, UpsertSupplierItemDto dto);
    Task DeactivateSupplierItemAsync(int supplierId, int itemId);
}
