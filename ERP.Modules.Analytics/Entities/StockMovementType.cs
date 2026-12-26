namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Analytics-owned mirror of the Inventory movement type (Stage 31 Крок 3):
/// the read side no longer imports the Inventory enum. Member names and order
/// are frozen — the read model stores the type as a string
/// (HasConversion&lt;string&gt;) and the movements DTO serializes it as a
/// number. Values must stay identical to
/// <c>ERP.Modules.Inventory.Entities.StockMovementType</c>.
/// </summary>
public enum StockMovementType
{
    Inbound,
    Outbound,
    Transfer,
}
