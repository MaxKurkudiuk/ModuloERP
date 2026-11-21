namespace ERP.Modules.CRM.Enums;

/// <summary>
/// Customer lifecycle state. Customers are never physically deleted — only
/// deactivated or blocked (a blocked customer cannot place orders).
/// </summary>
public enum CustomerStatus
{
    Active,   // Нормальний клієнт
    Inactive, // Деактивований, історія зберігається
    Blocked   // Заблокований, нові замовлення заборонені
}
