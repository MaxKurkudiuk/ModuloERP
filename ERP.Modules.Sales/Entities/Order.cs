namespace ERP.Modules.Sales.Entities;

public class Order
{
    public int Id { get; set; }
    public int UserId { get; set; } // Хто з менеджерів оформив замовлення

    // Stage 21: the customer lives in CRM (crm."Customers"); Sales keeps a
    // snapshot so an old order still shows the buyer even if the profile later
    // changes. Cross-schema reference is a plain int - no FK between schemas.
    // Nullable only for legacy rows created before the CRM migration.
    public int? CustomerId { get; set; }
    public string CustomerName { get; set; } = string.Empty; // snapshot, ≤200
    public string CustomerPhone { get; set; } = string.Empty; // snapshot, ≤32

    // Money breakdown computed by ICustomerDirectory when the order is priced.
    public decimal Subtotal { get; set; } // sum of lines before discounts
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public int PointsRedeemed { get; set; }
    public decimal PointsDiscountAmount { get; set; }

    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Unpaid;
    public decimal TotalAmount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Склад відвантаження: потрібен компенсації при скасуванні (повернення залишків).
    // Nullable — замовлення, створені до цієї колонки, складу не знають.
    public int? WarehouseId { get; set; }

    // True, якщо скасовано оплачене замовлення: клієнту винні повернення коштів
    // (обробить майбутній модуль Finance; Sales грошима не займається).
    public bool RefundRequired { get; set; }

    // Навігаційна властивість до позицій цього замовлення всередині модуля
    public List<OrderItem> Items { get; set; } = new();
}
