using System.Text.Json.Serialization;
using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

// Full customer card (GET /api/crm/customers/{id}). Metrics are owned by
// CustomerMetricsService (Step 5); Step 2 returns their current stored values.
public class CustomerDetailsDto
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? Notes { get; set; }
    public CustomerStatus Status { get; set; }

    public int OrdersCount { get; set; }
    public decimal TotalSpent { get; set; }
    public decimal PipelineAmount { get; set; }
    public DateTime? FirstOrderAt { get; set; }
    public DateTime? LastOrderAt { get; set; }
    public string RfmScore { get; set; } = "111";

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RfmSegment RfmSegment { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public LoyaltyAccountDto? Loyalty { get; set; }
}

// Loyalty balance/tier shown on the card. The ledger itself comes from
// GET /api/crm/customers/{id}/loyalty.
public class LoyaltyAccountDto
{
    public int PointsBalance { get; set; }
    public LoyaltyTier Tier { get; set; }
    public int TotalEarned { get; set; }
    public int TotalRedeemed { get; set; }
    public DateTime UpdatedAt { get; set; }
}
