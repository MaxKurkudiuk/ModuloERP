using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.Entities;

/// <summary>
/// One logged interaction with a customer (call, email, meeting, note, complaint).
/// Append-only: there is no edit or delete path, so the timeline stays truthful.
/// </summary>
public class CustomerInteraction
{
    public int Id { get; set; }

    public int CustomerId { get; set; }

    public InteractionType Type { get; set; }

    public string Subject { get; set; } = string.Empty; // ≤200, required

    public string? Notes { get; set; } // ≤2000

    public DateTime OccurredAt { get; set; } = DateTime.UtcNow; // UTC

    public string CreatedBy { get; set; } = string.Empty; // ≤256, from JWT

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Customer? Customer { get; set; }
}
