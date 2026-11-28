namespace ERP.Modules.CRM.Enums;

/// <summary>How a discount rule's <c>Value</c> is interpreted.</summary>
public enum DiscountType
{
    Percent, // Value is a percentage of the subtotal
    Fixed    // Value is an absolute amount in UAH
}
