namespace ERP.Modules.Sales.Entities;

// Stage 28: життєвий цикл доставки замовлення — дзеркало статусу відвантаження
// в ERP.Modules.Delivery (яке володіє самою ТТН). None = ТТН ще немає.
public enum DeliveryStatus
{
    None,       // Немає ТТН
    Created,    // ТТН створено
    InTransit,  // В дорозі
    Delivered,  // Доставлено
    Exception,  // Помилка доставки
    Cancelled   // ТТН скасовано
}
