namespace ERP.Modules.Analytics.Entities;

/// <summary>
/// Analytics-owned mirror of the Sales order status (Stage 31 Крок 3): the
/// read side no longer imports the Sales enum. Member names and order are
/// frozen — the read model stores the status as a string
/// (HasConversion&lt;string&gt;) and the order DTOs serialize it as a number,
/// so both the persisted values and the wire format depend on them. Values
/// must stay identical to <c>ERP.Modules.Sales.Entities.OrderStatus</c>.
/// </summary>
public enum OrderStatus
{
    Pending,
    Paid,
    Shipped,
    Cancelled,
}
