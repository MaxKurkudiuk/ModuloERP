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

    // Receive commits the status change first, then publishes
    // PurchaseOrderReceivedEvent; Inventory posts the inbound movements.
    // Repeating on a Received order is a no-op; /repost re-publishes explicitly.
    Task<PurchaseOrderDetailsDto> ReceiveOrderAsync(int id, string receivedBy);
    Task<PurchaseOrderDetailsDto> RepostAsync(int id, string receivedBy);
}
