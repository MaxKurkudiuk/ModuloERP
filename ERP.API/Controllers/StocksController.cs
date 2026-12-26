using ERP.Modules.Analytics.Queries;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Services;
using FluentValidation;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
// Stage 31 Крок 3: the GET endpoints bind/return the Analytics-owned mirrors
// (identical JSON/query-string shapes); the write and export endpoints keep
// the Inventory types. Aliases keep the two namespaces unambiguous (the Core
// PagedResult<T> is generic, so it is referenced by its full name inline).
using AnalyticsStockLevelDto = ERP.Modules.Analytics.DTOs.StockLevelDto;
using AnalyticsStockMovementQuery = ERP.Modules.Analytics.DTOs.StockMovementQuery;
using AnalyticsStockMovementDto = ERP.Modules.Analytics.DTOs.StockMovementDto;

namespace ERP.API.Controllers;

/// <summary>
/// Stock read side (Stage 22, Step 5): GETs answer from the <c>analytics</c>
/// read models through MediatR; adjust/transfer stay on the write service.
/// The Stage 27 movements export is the exception — it reads the write-side
/// journal directly so the file always mirrors the stored rows.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
[Authorize(Roles = "Admin,Manager,WarehouseWorker")]
public class StocksController(
    IInventoryService inventory,
    IMediator mediator,
    IStockMovementExportService movementExport,
    IValidator<TransferStockDto> transferValidator) : ControllerBase
{
    private readonly IInventoryService _inventory = inventory;
    private readonly IMediator _mediator = mediator;
    private readonly IStockMovementExportService _movementExport = movementExport;
    private readonly IValidator<TransferStockDto> _transferValidator = transferValidator;

    [HttpGet("{warehouseId:int}")]
    public async Task<ActionResult<IReadOnlyList<AnalyticsStockLevelDto>>> GetStocks(
        int warehouseId, CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetStockLevelsQuery(warehouseId), cancellationToken));

    [HttpGet("movements")]
    public async Task<ActionResult<ERP.Core.DTOs.PagedResult<AnalyticsStockMovementDto>>> GetMovements(
        [FromQuery] AnalyticsStockMovementQuery query, CancellationToken cancellationToken)
        => Ok(await _mediator.Send(new GetStockMovementsQuery(query), cancellationToken));

    /// <summary>
    /// Exports the stock-movement journal as .xlsx or .csv (Stage 27). The
    /// filters and ordering match GET /api/v1/stocks/movements; paging is ignored
    /// because an export always contains every matching row. Returns 400 when
    /// the format is neither "xlsx" nor "csv".
    /// </summary>
    /// <param name="query">Journal filters: warehouse, type and date range.</param>
    /// <param name="format">File format: xlsx or csv (case-insensitive).</param>
    /// <param name="cancellationToken">Request cancellation token.</param>
    [HttpGet("movements/export")]
    public async Task<IActionResult> ExportMovements(
        [FromQuery] StockMovementQuery query,
        [FromQuery] string? format,
        CancellationToken cancellationToken)
    {
        if (!StockMovementExportFormats.TryParse(format, out var exportFormat))
        {
            ModelState.AddModelError(
                nameof(format),
                "Непідтримуваний формат експорту. Дозволені значення: xlsx, csv.");
            return ValidationProblem(ModelState);
        }

        var bytes = await _movementExport.ExportMovementsAsync(query, exportFormat, cancellationToken);

        return exportFormat switch
        {
            StockMovementExportFormat.Xlsx => File(
                bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                "stock-movements.xlsx"),
            _ => File(bytes, "text/csv", "stock-movements.csv"),
        };
    }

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
