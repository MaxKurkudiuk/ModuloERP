using MediatR;

namespace ERP.Core.Events;

/// <summary>
/// Published by Sales after an order is committed (<c>CommitAsync</c> succeeded).
/// Unlike <see cref="OrderCreatedEvent"/>, this fires only after the transaction commits,
/// so a rolled-back order never produces an orphan invoice. Consumed by Finance for
/// automatic invoicing and by CRM/Analytics for read-model projections.
/// Immutable: an event is a fact and must not change after publishing.
/// </summary>
public sealed record OrderCommittedEvent : INotification
{
    public int OrderId { get; init; }
    public int UserId { get; init; } // Хто оформив замовлення
    public int WarehouseId { get; init; } // З якого складу клієнт купує товар
    // Stage 21: sales no longer stores a jsonb CustomerInfo column. This string
    // remains a serialized { name, phone } snapshot so Finance keeps working.
    public string CustomerInfo { get; init; } = string.Empty;

    // CRM projection data (Stage 21). CustomerId is null for legacy orders.
    public int? CustomerId { get; init; }
    public string CustomerName { get; init; } = string.Empty;
    public string CustomerPhone { get; init; } = string.Empty;
    public decimal Subtotal { get; init; }
    public decimal DiscountPercent { get; init; }
    public decimal DiscountAmount { get; init; }
    public int PointsRedeemed { get; init; }
    public decimal PointsDiscountAmount { get; init; }

    public decimal TotalAmount { get; init; }
    public DateTime CreatedAt { get; init; }
    public List<OrderInvoiceItem> Items { get; init; } = new();
}

/// <summary>
/// Snapshot of an order line for invoicing and read-model projections.
/// Carries code/name/price so consumers don't need to re-join the catalog.
/// </summary>
public sealed record OrderInvoiceItem
{
    public int ItemId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}
