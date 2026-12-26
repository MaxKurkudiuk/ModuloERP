using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Reorder rules (Stage 20.5): one threshold per (warehouse, item) pair.
/// Admin/Manager only; WarehouseWorker gets 403.
/// </summary>
[ApiController]
[Route("api/v1/purchasing/reorder-rules")]
[Authorize(Roles = "Admin,Manager")]
public class ReorderRulesController(
    IReorderService reorder,
    IValidator<SaveReorderRuleDto> ruleValidator) : ControllerBase
{
    private readonly IReorderService _reorder = reorder;
    private readonly IValidator<SaveReorderRuleDto> _ruleValidator = ruleValidator;

    // Parameter is named `filter` for consistency with the suppliers endpoint.
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ReorderRuleDto>>> GetRules(
        [FromQuery] ReorderRuleQuery filter)
        => Ok(await _reorder.GetRulesAsync(filter));

    [HttpPost]
    public async Task<ActionResult<ReorderRuleDto>> CreateRule(
        [FromBody] SaveReorderRuleDto request)
    {
        var invalid = await ValidateAsync(request);
        if (invalid is not null)
        {
            return invalid;
        }

        var created = await _reorder.CreateRuleAsync(request);
        // There is no GET-by-id for rules (the list is the read model), so the
        // Location header points at the rule's own route instead.
        return Created($"/api/v1/purchasing/reorder-rules/{created.Id}", created);
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ReorderRuleDto>> UpdateRule(
        int id, [FromBody] SaveReorderRuleDto request)
    {
        var invalid = await ValidateAsync(request);
        if (invalid is not null)
        {
            return invalid;
        }

        return Ok(await _reorder.UpdateRuleAsync(id, request));
    }

    // Soft delete: the rule row stays (unique pair) and can be reactivated
    // through PUT with IsActive = true.
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteRule(int id)
    {
        await _reorder.DeactivateRuleAsync(id);
        return NoContent();
    }

    private async Task<ActionResult?> ValidateAsync(SaveReorderRuleDto request)
    {
        var validation = await _ruleValidator.ValidateAsync(request);
        if (validation.IsValid)
        {
            return null;
        }

        foreach (var failure in validation.Errors)
        {
            ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
        }
        return ValidationProblem(ModelState);
    }
}
