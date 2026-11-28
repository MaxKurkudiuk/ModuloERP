using ERP.Modules.CRM.Data;
using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Entities;
using Microsoft.EntityFrameworkCore;

namespace ERP.Modules.CRM.Services;

public class DiscountRuleService(CrmDbContext crmDb) : IDiscountRuleService
{
    private readonly CrmDbContext _crmDb = crmDb;

    public async Task<IReadOnlyList<DiscountRuleDto>> GetRulesAsync()
    {
        var rules = await _crmDb.DiscountRules
            .AsNoTracking()
            .OrderByDescending(r => r.Priority)
            .ThenByDescending(r => r.Id)
            .ToListAsync();

        return rules.Select(ToDto).ToList();
    }

    public async Task<DiscountRuleDto> CreateAsync(SaveDiscountRuleDto dto)
    {
        var now = DateTime.UtcNow;

        var rule = new DiscountRule
        {
            Name = dto.Name.Trim(),
            Type = dto.Type,
            Value = dto.Value,
            AppliesToTier = dto.AppliesToTier,
            AppliesToSegment = dto.AppliesToSegment,
            MinOrderAmount = dto.MinOrderAmount,
            ValidFrom = EnsureUtc(dto.ValidFrom),
            ValidTo = EnsureUtc(dto.ValidTo),
            Priority = dto.Priority,
            IsActive = dto.IsActive,
            CreatedAt = now,
            UpdatedAt = now,
        };

        _crmDb.DiscountRules.Add(rule);
        await _crmDb.SaveChangesAsync();

        return ToDto(rule);
    }

    public async Task<DiscountRuleDto> UpdateAsync(int id, SaveDiscountRuleDto dto)
    {
        var rule = await FindAsync(id);

        rule.Name = dto.Name.Trim();
        rule.Type = dto.Type;
        rule.Value = dto.Value;
        rule.AppliesToTier = dto.AppliesToTier;
        rule.AppliesToSegment = dto.AppliesToSegment;
        rule.MinOrderAmount = dto.MinOrderAmount;
        rule.ValidFrom = EnsureUtc(dto.ValidFrom);
        rule.ValidTo = EnsureUtc(dto.ValidTo);
        rule.Priority = dto.Priority;
        rule.IsActive = dto.IsActive;
        rule.UpdatedAt = DateTime.UtcNow;

        await _crmDb.SaveChangesAsync();

        return ToDto(rule);
    }

    public async Task DeactivateAsync(int id)
    {
        var rule = await FindAsync(id);

        // Soft delete: history (orders snapshot the rule id/name) stays valid.
        if (rule.IsActive)
        {
            rule.IsActive = false;
            rule.UpdatedAt = DateTime.UtcNow;
            await _crmDb.SaveChangesAsync();
        }
    }

    private async Task<DiscountRule> FindAsync(int id) =>
        await _crmDb.DiscountRules.FirstOrDefaultAsync(r => r.Id == id)
        ?? throw new KeyNotFoundException($"Правило знижки з Id={id} не знайдено.");

    private static DiscountRuleDto ToDto(DiscountRule rule) => new()
    {
        Id = rule.Id,
        Name = rule.Name,
        Type = rule.Type,
        Value = rule.Value,
        AppliesToTier = rule.AppliesToTier,
        AppliesToSegment = rule.AppliesToSegment,
        MinOrderAmount = rule.MinOrderAmount,
        ValidFrom = rule.ValidFrom,
        ValidTo = rule.ValidTo,
        Priority = rule.Priority,
        IsActive = rule.IsActive,
        CreatedAt = rule.CreatedAt,
        UpdatedAt = rule.UpdatedAt,
    };

    // Npgsql rejects Unspecified-Kind parameters against timestamptz columns.
    private static DateTime? EnsureUtc(DateTime? value) => value?.Kind switch
    {
        null => null,
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.Value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value.Value, DateTimeKind.Utc),
    };
}
