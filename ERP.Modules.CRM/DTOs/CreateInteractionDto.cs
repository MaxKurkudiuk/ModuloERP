using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

// POST /api/crm/customers/{id}/interactions. OccurredAt is optional and
// defaults to "now"; it may not be in the future beyond a small clock skew.
public class CreateInteractionDto
{
    public InteractionType Type { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime? OccurredAt { get; set; }
}
