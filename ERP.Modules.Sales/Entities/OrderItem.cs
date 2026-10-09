namespace ERP.Modules.Sales.Entities;

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ItemId { get; set; } // Логічне посилання на core_items.Id
    public int Quantity { get; set; }
    public decimal PriceAtSale { get; set; } // Історична ціна на момент продажу

    public Order? Order { get; set; }
}
