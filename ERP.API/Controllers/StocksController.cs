using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.API.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Manager,WarehouseWorker")]
public class StocksController(
    IInventoryService inventory,
    IValidator<TransferStockDto> transferValidator) : ControllerBase
{
    private readonly IInventoryService _inventory = inventory;
    private readonly IValidator<TransferStockDto> _transferValidator = transferValidator;

    [HttpGet("{warehouseId:int}")]
    public async Task<ActionResult<IReadOnlyList<StockDto>>> GetStocks(int warehouseId)
        => Ok(await _inventory.GetStocksByWarehouseAsync(warehouseId));

    [HttpGet("movements")]
    public async Task<ActionResult<PagedResult<StockMovementDto>>> GetMovements(
        [FromQuery] StockMovementQuery query)
        => Ok(await _inventory.GetMovementsAsync(query));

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
