using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Dashboard read side (Stage 22, Step 5). Both routes keep their original
/// contract but now answer from the <c>analytics</c> read models through
/// MediatR - no cross-schema joins on the request path.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize]
public class AnalyticsController(IMediator mediator) : ControllerBase
{
    private readonly IMediator _mediator = mediator;

    [HttpGet("summary")]
    public async Task<ActionResult<AnalyticsSummaryDto>> GetSummary(CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetDashboardSummaryQuery(), cancellationToken));

    [HttpGet("low-stock")]
    public async Task<ActionResult<IReadOnlyList<LowStockItemDto>>> GetLowStock(
        [FromQuery] int? threshold, CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetLowStockQuery(threshold ?? 5), cancellationToken));
}
