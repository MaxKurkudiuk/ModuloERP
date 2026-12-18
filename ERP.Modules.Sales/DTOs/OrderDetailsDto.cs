using ERP.Modules.Sales.Entities;

namespace ERP.Modules.Sales.DTOs;

public class OrderDetailsDto
{
    public int Id { get; set; }
    public int UserId { get; set; }

    /// <summary>Null only for legacy orders created before the CRM migration.</summary>
    public int? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty;
    public string CustomerPhone { get; set; } = string.Empty;

    public decimal Subtotal { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public int PointsRedeemed { get; set; }
    public decimal PointsDiscountAmount { get; set; }

    public OrderStatus Status { get; set; }
    public PaymentStatus PaymentStatus { get; set; }
    public decimal TotalAmount { get; set; }
    public DateTime CreatedAt { get; set; }

    // True when a Paid order was cancelled: the customer is owed a money refund.
    public bool RefundRequired { get; set; }

    // Stage 28: filled by ERP.Modules.Delivery when a ТТН is created/synced.
    public string? TrackingNumber { get; set; }
    public int? ShippingProviderId { get; set; }
    public DateTime? ShippedAt { get; set; }
    public decimal DeliveryCost { get; set; }
    public DeliveryStatus DeliveryStatus { get; set; }

    public List<OrderItemDetailsDto> Items { get; set; } = [];
}
