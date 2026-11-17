using ERP.Modules.Purchasing.DTOs;

namespace ERP.Modules.Purchasing.Services;

public interface IPurchaseOrderService
{
    Task<PagedResult<PurchaseOrderDto>> GetOrdersAsync(PurchaseOrderQuery query);
    Task<PurchaseOrderDetailsDto> GetOrderAsync(int id);

    Task<PurchaseOrderDetailsDto> CreateOrderAsync(CreatePurchaseOrderDto dto, string createdBy);
    Task<PurchaseOrderDetailsDto> UpdateOrderAsync(int id, CreatePurchaseOrderDto dto);

    Task<PurchaseOrderDetailsDto> MarkOrderedAsync(int id);
    Task<PurchaseOrderDetailsDto> CancelOrderAsync(int id);

    // Step 3: status-only transition. Step 4 publishes PurchaseOrderReceivedEvent
    // and lets Inventory post the inbound movements.
    Task<PurchaseOrderDetailsDto> ReceiveOrderAsync(int id);
}
