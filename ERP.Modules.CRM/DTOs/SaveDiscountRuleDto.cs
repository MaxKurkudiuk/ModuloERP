using System.Text.Json.Serialization;
using ERP.Modules.CRM.Enums;

namespace ERP.Modules.CRM.DTOs;

/// <summary>
/// Create/update payload for a discount rule (Stage 21, Step 4). <c>IsActive</c>
/// is part of the payload so an update can reactivate a deactivated rule.
/// </summary>
public class SaveDiscountRuleDto
{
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
    public bool IsActive { get; set; } = true;
}
