namespace ERP.Modules.Sales.Entities;

public class Order
{
    public int Id { get; set; }
    public int UserId { get; set; } // Хто з менеджерів оформив замовлення
    public string CustomerInfo { get; set; } = "{}"; // Рядок, який мапиться в JSONB (ПІБ, телефон, адреса)
    public OrderStatus Status { get; set; } = OrderStatus.Pending;
    public decimal TotalAmount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Навігаційна властивість до позицій цього замовлення всередині модуля
    public List<OrderItem> Items { get; set; } = new();
}
