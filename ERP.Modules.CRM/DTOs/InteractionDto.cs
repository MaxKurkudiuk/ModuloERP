using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

// One timeline entry. Interactions are append-only: there is no update or
// delete route, so this DTO is only ever produced by the API.
public class InteractionDto
{
    public int Id { get; set; }
    public int CustomerId { get; set; }
    public InteractionType Type { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime OccurredAt { get; set; }
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
