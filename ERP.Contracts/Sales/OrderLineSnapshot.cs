namespace ERP.Contracts.Sales;

/// <summary>
/// Order-line snapshot shared by the Sales order events — a superset of the legacy
/// <c>OrderStockItem</c> / <c>OrderInvoiceItem</c> DTOs, so consumers never need
/// to re-join the catalog. Publishers fill every field at publish time: UnitPrice
/// comes from the historical price snapshot and Code/Name from the catalog — the
/// data is available in the request that publishes the event (creation, commit or
/// cancellation).
/// </summary>
public sealed record OrderLineSnapshot
{
    public int ItemId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}
