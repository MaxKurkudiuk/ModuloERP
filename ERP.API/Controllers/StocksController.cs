using ERP.Modules.Analytics.Queries;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Services;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

/// <summary>
/// Stock read side (Stage 22, Step 5): GETs answer from the <c>analytics</c>
/// read models through MediatR; adjust/transfer stay on the write service.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Manager,WarehouseWorker")]
public class StocksController(
    IInventoryService inventory,
    IMediator mediator,
    IValidator<TransferStockDto> transferValidator) : ControllerBase
{
    private readonly IInventoryService _inventory = inventory;
    private readonly IMediator _mediator = mediator;
    private readonly IValidator<TransferStockDto> _transferValidator = transferValidator;

    [HttpGet("{warehouseId:int}")]
    public async Task<ActionResult<IReadOnlyList<StockDto>>> GetStocks(
        int warehouseId, CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetStockLevelsQuery(warehouseId), cancellationToken));

    [HttpGet("movements")]
    public async Task<ActionResult<PagedResult<StockMovementDto>>> GetMovements(
        [FromQuery] StockMovementQuery query, CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetStockMovementsQuery(query), cancellationToken));

    [HttpPost("adjust")]
    public async Task<ActionResult<StockDto>> AdjustStock(AdjustStockDto request)
        => Ok(await _inventory.AdjustStockAsync(request, User.Identity?.Name ?? "system"));

    [HttpPost("transfer")]
    public async Task<ActionResult<StockDto>> TransferStock(TransferStockDto request)
    {
        var validation = await _transferValidator.ValidateAsync(request);
        if (!validation.IsValid)
        {
            foreach (var failure in validation.Errors)
            {
                ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);
            }
            return ValidationProblem(ModelState);
        }

        return Ok(await _inventory.TransferStockAsync(request, User.Identity?.Name ?? "system"));
    }
}
