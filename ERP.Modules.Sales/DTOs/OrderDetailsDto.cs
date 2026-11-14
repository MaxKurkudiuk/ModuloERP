using ERP.Modules.Sales.Entities;

namespace ERP.Modules.Sales.DTOs;

public class OrderDetailsDto
{
    public int Id { get; set; }
    public int UserId { get; set; }
    public OrderStatus Status { get; set; }
    public PaymentStatus PaymentStatus { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTime CreatedAt { get; set; }

    /// <summary>Raw JSON exactly as stored in the JSONB column.</summary>
    public string CustomerInfo { get; set; } = "{}";

    // True when a Paid order was cancelled: the customer is owed a money refund.
    public bool RefundRequired { get; set; }

    public List<OrderItemDetailsDto> Items { get; set; } = [];
}
