namespace ERP.Modules.CRM.Entities;

/// <summary>
/// CRM-side mirror of the sales order status (Stage 31 Крок 4, following the
/// Крок 3 Analytics enum-mirror precedent): the member names are identical to
/// the status strings the Sales contract carries ("Pending"/"Paid"/"Shipped"/
/// "Cancelled") and <c>CustomerOrders.Status</c> is stored as a string, so
/// replacing <c>ERP.Modules.Sales.Entities.OrderStatus</c> with this enum
/// keeps every stored value byte-identical — no migration. CRM owns the enum
/// now and no longer references the Sales module.
/// <para>
/// Unknown status strings arriving through events are logged and skipped by
/// the projection/reconcile (ADR 0004 §4 — version drift never silent).
/// </para>
/// </summary>
public enum CustomerOrderStatus
{
    Pending,  // Очікує оплати
    Paid,     // Оплачено
    Shipped,  // Відвантажено/Доставлено
    Cancelled // Скасовано
}