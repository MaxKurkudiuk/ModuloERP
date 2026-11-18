using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Enums;

namespace ERP.Modules.Purchasing.Services;

public interface IPurchaseOrderService
{
    Task<PagedResult<PurchaseOrderDto>> GetOrdersAsync(PurchaseOrderQuery query);
    Task<PurchaseOrderDetailsDto> GetOrderAsync(int id);

    // Source distinguishes manual drafts from automatic reorder drafts. Reorder
    // runs pass AutoReorder and call this inside their own transaction, so the
    // whole run commits or rolls back together.
    Task<PurchaseOrderDetailsDto> CreateOrderAsync(
        CreatePurchaseOrderDto dto, string createdBy, PurchaseOrderSource source);
    Task<PurchaseOrderDetailsDto> UpdateOrderAsync(int id, CreatePurchaseOrderDto dto);

    Task<PurchaseOrderDetailsDto> MarkOrderedAsync(int id);
    Task<PurchaseOrderDetailsDto> CancelOrderAsync(int id);

    // Receive commits the status change first, then publishes
    // PurchaseOrderReceivedEvent; Inventory posts the inbound movements.
    // Repeating on a Received order is a no-op; /repost re-publishes explicitly.
    Task<PurchaseOrderDetailsDto> ReceiveOrderAsync(int id, string receivedBy);
    Task<PurchaseOrderDetailsDto> RepostAsync(int id, string receivedBy);
}
