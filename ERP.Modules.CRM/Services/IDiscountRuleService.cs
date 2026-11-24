using ERP.Modules.CRM.DTOs;

namespace ERP.Modules.CRM.Services;

/// <summary>
/// Discount rule management (Stage 21, Step 4). Rules are deactivated, never
/// deleted, so historical orders keep pointing at a rule that still exists.
/// </summary>
public interface IDiscountRuleService
{
    Task<IReadOnlyList<DiscountRuleDto>> GetRulesAsync();
    Task<DiscountRuleDto> CreateAsync(SaveDiscountRuleDto dto);
    Task<DiscountRuleDto> UpdateAsync(int id, SaveDiscountRuleDto dto);
    Task DeactivateAsync(int id);
}
