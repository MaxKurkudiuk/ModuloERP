namespace ERP.Modules.Sales.Entities;

public class Order
{
    public int Id { get; set; }
    public int UserId { get; set; } // Хто з менеджерів оформив замовлення
    public string CustomerInfo { get; set; } = "{}"; // Рядок, який мапиться в JSONB (ПІБ, телефон, адреса)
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
