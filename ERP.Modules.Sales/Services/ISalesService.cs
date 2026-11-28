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
}
