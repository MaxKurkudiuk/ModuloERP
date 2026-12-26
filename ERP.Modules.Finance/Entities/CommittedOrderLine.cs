namespace ERP.Modules.Finance.Entities;

/// <summary>
/// One line of the <see cref="CommittedOrder"/> projection (Stage 31 Крок 2):
/// the immutable catalog snapshot carried by <c>OrderLineSnapshot</c>, so the
/// /sync repair path recreates invoice items with real codes/names instead of
/// the old "—" placeholders.
/// </summary>
public class CommittedOrderLine
{
    public int Id { get; set; }

    public int OrderId { get; set; } // logical FK to finance."CommittedOrders".OrderId (same schema)
    public int ItemId { get; set; } // logical reference to core."Items".Id
    public string Code { get; set; } = string.Empty; // ≤64
    public string Name { get; set; } = string.Empty; // ≤200
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; } // numeric(14,2)

    public CommittedOrder? CommittedOrder { get; set; }
}