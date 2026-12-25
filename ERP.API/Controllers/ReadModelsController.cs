using ERP.Modules.Analytics.Commands;
using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ERP.API.Controllers;

/// <summary>
/// Read-model operations (Stage 22, Step 6). Status is a read query; rebuild
/// and reconcile are MediatR commands behind the same Admin-only gate, because
/// they rewrite the analytics schema.
/// </summary>
[ApiController]
[Route("api/v1/analytics/read-models")]
[Authorize(Roles = "Admin")]
public class ReadModelsController(IMediator mediator) : ControllerBase
{
    private readonly IMediator _mediator = mediator;

    [HttpGet("status")]
    public async Task<ActionResult<ReadModelStatusDto>> GetStatus(CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetReadModelStatusQuery(), cancellationToken));

    // An empty body (or { "projections": null }) rebuilds every projection in
    // dependency order; a list rebuilds only those projections.
    [HttpPost("rebuild")]
    public async Task<ActionResult<ReadModelRebuildDto>> Rebuild(
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RebuildReadModelsRequest? request,
        CancellationToken cancellationToken)
        => Ok(await _mediator.Send(
            new RebuildReadModelsCommand(request?.Projections), cancellationToken));

    [HttpPost("reconcile")]
    public async Task<ActionResult<ReadModelReconciliationDto>> Reconcile(
        CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new ReconcileReadModelsCommand(), cancellationToken));
}
