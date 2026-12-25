using ERP.Modules.Analytics.DTOs;
using ERP.Modules.Analytics.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Dashboard read side (Stage 22, Step 5; chart endpoints added in Stage 24).
/// Every route answers from the <c>analytics</c> read models through MediatR -
/// no cross-schema joins on the request path.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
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

    [HttpGet("sales-dynamics")]
    public async Task<ActionResult<IReadOnlyList<SalesDynamicsDto>>> GetSalesDynamics(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string? groupBy,
        CancellationToken cancellationToken)
        => Ok(await _mediator.Send(
            new GetSalesDynamicsQuery(from, to, groupBy), cancellationToken));

    [HttpGet("orders-by-warehouse")]
    public async Task<ActionResult<IReadOnlyList<OrdersByWarehouseDto>>> GetOrdersByWarehouse(
        [FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetOrdersByWarehouseQuery(from, to), cancellationToken));
}
