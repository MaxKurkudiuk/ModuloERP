namespace ERP.Modules.Purchasing.Enums;

/// <summary>
/// Purchase order lifecycle (Stage 20).
/// Allowed transitions: Draft → Ordered | Cancelled; Ordered → Received | Cancelled.
/// Received and Cancelled are terminal. Repeating the current status is a no-op.
/// </summary>
public enum PurchaseOrderStatus
{
    Draft,
    Ordered,
    Received,
    Cancelled,
}
