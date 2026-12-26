using ERP.Modules.CRM.DTOs;
using ERP.Modules.CRM.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Discount rule management (Stage 21, Step 4). Managers can read the rules
/// (they explain the price a customer sees); only Admin can change them.
/// Deactivation is a soft delete - orders snapshot the rule they used.
/// </summary>
[ApiController]
[Route("api/v1/crm/discount-rules")]
[Authorize(Roles = "Admin,Manager")]
public class DiscountRulesController(
    IDiscountRuleService rules,
    IValidator<SaveDiscountRuleDto> saveValidator) : ControllerBase
{
    private readonly IDiscountRuleService _rules = rules;
    private readonly IValidator<SaveDiscountRuleDto> _saveValidator = saveValidator;

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<DiscountRuleDto>>> GetRules()
        => Ok(await _rules.GetRulesAsync());

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<DiscountRuleDto>> Create([FromBody] SaveDiscountRuleDto request)
    {
        if (!await ValidateAsync(request))
        {
            return ValidationProblem(ModelState);
        }

        var created = await _rules.CreateAsync(request);
        return CreatedAtAction(nameof(GetRules), new { id = created.Id }, created);
    }

    [HttpPut("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<DiscountRuleDto>> Update(
        int id, [FromBody] SaveDiscountRuleDto request)
    {
        if (!await ValidateAsync(request))
        {
            return ValidationProblem(ModelState);
        }

        return Ok(await _rules.UpdateAsync(id, request));
    }

    [HttpDelete("{id:int}")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> Deactivate(int id)
    {
        await _rules.DeactivateAsync(id);
        return NoContent();
    }

    private async Task<bool> ValidateAsync(SaveDiscountRuleDto request)
    {
        var validation = await _saveValidator.ValidateAsync(request);
        if (validation.IsValid)
        {
            return true;
        }

        foreach (var failure in validation.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }

        return false;
    }
}
