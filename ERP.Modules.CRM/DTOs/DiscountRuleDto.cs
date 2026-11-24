using System.Text.Json.Serialization;
using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

/// <summary>
/// Discount rule as returned by the API (Stage 21, Step 4). <c>AppliesToSegment</c>
/// serializes as a stable string key like the customer card; the other enums stay
/// numeric (no global string-enum converter).
/// </summary>
public class DiscountRuleDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public DiscountType Type { get; set; }
    public decimal Value { get; set; }
    public LoyaltyTier? AppliesToTier { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public RfmSegment? AppliesToSegment { get; set; }

    public decimal? MinOrderAmount { get; set; }
    public DateTime? ValidFrom { get; set; }
    public DateTime? ValidTo { get; set; }
    public int Priority { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
