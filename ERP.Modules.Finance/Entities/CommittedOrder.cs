namespace ERP.Modules.Finance.Entities;

/// <summary>
/// Finance-local projection of a committed sales order (Stage 31 Крок 2,
/// ADR 0003). Populated from <c>OrderCommittedIntegrationEvent</c> by the
/// legacy MediatR handler and the bus consumer — the same event that creates
/// the invoice. It is Finance's own record of committed orders: the repair
/// source for POST /api/finance/invoices/sync and the order-data source for
/// fiscal receipts, so Finance never reads the sales schema again.
/// </summary>
public class CommittedOrder
{
    // Natural key from the event (logical reference to sales."Orders".Id —
    // no FK between schemas). Not an identity column: the value arrives
    // with the event.
    public int OrderId { get; set; }

    public string CustomerName { get; set; } = string.Empty; // snapshot, ≤200
    public string CustomerInfo { get; set; } = string.Empty; // JSONB snapshot { name, phone }
    public decimal Subtotal { get; set; } // numeric(14,2)
    public decimal TotalAmount { get; set; } // numeric(14,2)

    /// <summary>The commit moment: the event OccurredAt (legacy CreatedAt on the handler path).</summary>
    public DateTime CommittedAt { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation to the immutable line snapshot (sync/fiscal read them
    // together with the header).
    public List<CommittedOrderLine> Lines { get; set; } = new();
}