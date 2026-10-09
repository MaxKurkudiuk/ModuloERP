namespace ERP.Modules.Sales.Entities;

public enum OrderStatus
{
    Pending,  // Очікує оплати
    Paid,     // Оплачено
    Shipped,  // Відвантажено/Доставлено
    Cancelled // Скасовано
}
