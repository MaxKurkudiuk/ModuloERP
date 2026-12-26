namespace ERP.Modules.CRM.Entities;

/// <summary>
/// CRM-side projection of a sales order. Keeps only the amount, status and
/// dates needed for LTV/RFM metrics, so CRM never duplicates order lines.
/// <see cref="OrderId"/> is unique, which makes event handling idempotent.
/// <para>
/// Mirrors the Sales contract status strings through
/// <see cref="CustomerOrderStatus"/> (Stage 31 Крок 4): the member names are
/// kept identical, so the stored values can never drift from Sales; the
/// column is stored as a string.
/// </para>
/// </summary>
public class CustomerOrder
{
    public int Id { get; set; }

    public int OrderId { get; set; } // unique, logical reference to sales."Orders"

    public int CustomerId { get; set; }

    public decimal TotalAmount { get; set; } // numeric(14,2)

    public CustomerOrderStatus Status { get; set; } = CustomerOrderStatus.Pending;

    public DateTime OrderedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Set on the first transition to Paid/Shipped — the revenue date.</summary>
    public DateTime? RevenueAt { get; set; }

    public DateTime? CancelledAt { get; set; }

    public int PointsEarned { get; set; }

    public int PointsRedeemed { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Customer? Customer { get; set; }
}
