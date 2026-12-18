using ERP.Modules.Sales.DTOs;
using ERP.Modules.Sales.Entities;

namespace ERP.Modules.Sales.Services;

public interface ISalesService
{
    Task<OrderDetailsDto> CreateOrderAsync(CreateOrderDto dto, int userId);
    Task<IReadOnlyList<OrderDetailsDto>> GetOrdersAsync(int? customerId = null);
    Task<OrderDetailsDto> GetOrderAsync(int id);
    Task<OrderDetailsDto> UpdateOrderStatusAsync(int id, OrderStatus status);
    Task<OrderDetailsDto> UpdateOrderPaymentStatusAsync(int id, PaymentStatus status);

    /// <summary>
    /// Stage 28: mirrors a created/synced ТТН back onto the order. The delivery
    /// module owns the shipment rows but never the sales schema, so the write
    /// stays behind this narrow method. <paramref name="shippedAt"/> is null
    /// when the caller does not want to change it; the value must be UTC.
    /// </summary>
    Task UpdateOrderDeliveryAsync(
        int orderId,
        string? trackingNumber,
        int? shippingProviderId,
        decimal deliveryCost,
        DeliveryStatus deliveryStatus,
        DateTime? shippedAt);
}
