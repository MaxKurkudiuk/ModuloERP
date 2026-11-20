using ERP.Modules.Purchasing.DTOs;

namespace ERP.Modules.Purchasing.Services;

/// <summary>
/// Reorder points (Stage 20.5): CRUD for per-(warehouse,item) thresholds,
/// stock-based suggestions and automatic Draft order generation.
/// </summary>
public interface IReorderService
{
    Task<IReadOnlyList<ReorderRuleDto>> GetRulesAsync(ReorderRuleQuery query);
    Task<ReorderRuleDto> CreateRuleAsync(SaveReorderRuleDto dto);
    Task<ReorderRuleDto> UpdateRuleAsync(int id, SaveReorderRuleDto dto);

    // Soft deactivate: the row stays so the unique (WarehouseId, ItemId)
    // index keeps one rule per pair and PUT can reactivate it.
    Task DeactivateRuleAsync(int id);

    Task<IReadOnlyList<ReorderSuggestionDto>> GetSuggestionsAsync();

    // Creates one Draft order per (supplier, warehouse) in a single
    // Purchasing transaction. Idempotent per pair while an order is open.
    Task<ReorderGenerationResultDto> GenerateDraftsAsync(string actor);
}
