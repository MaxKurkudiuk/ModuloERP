using ERP.Modules.Purchasing.DTOs;
using ERP.Modules.Purchasing.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Reorder evaluation (Stage 20.5). Suggestions are a per-rule equivalent of
/// GET /api/v1/analytics/low-stock; generate creates Draft orders for every
/// triggered rule, grouped by (supplier, warehouse). Admin/Manager only.
/// </summary>
[ApiController]
[Route("api/v1/purchasing/reorder")]
[Authorize(Roles = "Admin,Manager")]
public class ReorderController(IReorderService reorder) : ControllerBase
{
    private readonly IReorderService _reorder = reorder;

    [HttpGet("suggestions")]
    public async Task<ActionResult<IReadOnlyList<ReorderSuggestionDto>>> GetSuggestions()
        => Ok(await _reorder.GetSuggestionsAsync());

    // Manual run of the same routine the background worker uses. Idempotent
    // while an order for the pair is open: the second run skips it.
    [HttpPost("generate")]
    public async Task<ActionResult<ReorderGenerationResultDto>> Generate()
        => Ok(await _reorder.GenerateDraftsAsync(Actor()));

    private string Actor() => User.Identity?.Name ?? "system";
}
