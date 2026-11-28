using System.Text.Json.Serialization;
using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

// Listing row (GET /api/crm/customers). Carries the metrics and tier the list
// columns need, so the frontend does not fetch each customer card separately.
// RfmSegment is the one enum exposed as a stable string key ("Champions"),
// because the frontend maps those keys to Ukrainian labels.
public class CustomerListDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public CustomerStatus Status { get; set; }
    public LoyaltyTier Tier { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RfmSegment RfmSegment { get; set; }

    public int OrdersCount { get; set; }
    public decimal TotalSpent { get; set; }
    public DateTime? LastOrderAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
