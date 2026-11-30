using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Read-model operations (Stage 22). Status is a read query; rebuild and
/// reconcile (Step 6) are commands behind the same Admin-only gate.
/// </summary>
[ApiController]
[Route("api/analytics/read-models")]
[Authorize(Roles = "Admin")]
public class ReadModelsController(IMediator mediator) : ControllerBase
{
    private readonly IMediator _mediator = mediator;

    [HttpGet("status")]
    public async Task<ActionResult<ReadModelStatusDto>> GetStatus(CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetReadModelStatusQuery(), cancellationToken));
}
