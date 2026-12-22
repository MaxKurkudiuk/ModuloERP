namespace ERP.Contracts.Sales;

/// <summary>
/// Order-line snapshot shared by the Sales order events — a superset of the legacy
/// <c>OrderStockItem</c> / <c>OrderInvoiceItem</c> DTOs, so consumers never need
/// to re-join the catalog. The creation/commit publishers fill every field at
/// publish time: UnitPrice comes from the order line's price snapshot and
/// Code/Name from the catalog. The cancellation publisher carries keys only
/// (ItemId + Quantity) — its consumers (stock return, analytics projection)
/// read nothing else, and the legacy bridge mapping drops Items anyway.
/// </summary>
public sealed record OrderLineSnapshot
{
    public int ItemId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}
