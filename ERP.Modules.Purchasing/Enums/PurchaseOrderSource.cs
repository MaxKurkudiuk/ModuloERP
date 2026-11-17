namespace ERP.Modules.Purchasing.Enums;

/// <summary>
/// How a purchase order came to exist (Stage 20).
/// AutoReorder drafts are produced by the reorder service in step 5.
/// </summary>
public enum PurchaseOrderSource
{
    Manual,
    AutoReorder,
}
