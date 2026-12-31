using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Services;
using ERP.Services.Inventory.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ERP.Services.Inventory.Controllers;

/// <summary>
/// Stage 32 Крок 2: stock endpoints of the extracted Inventory service on the
/// bare <c>/api/stocks</c> routes. GETs read the service's own
/// <see cref="IStockReadService"/> (InventoryDbContext + ICatalogReader) with
/// the same JSON/filter/paging semantics the Analytics read models used to
/// serve; adjust/transfer stay on the write service; the export keeps the
/// write-side journal. Role gate mirrors the monolith controller.
/// </summary>
[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = "Admin,Manager,WarehouseWorker")]
public class StocksController(
    IInventoryService inventory,
    IStockReadService stockRead,
    IStockMovementExportService movementExport,
    IValidator<TransferStockDto> transferValidator) : ControllerBase
{
    private readonly IInventoryService _inventory = inventory;
    private readonly IStockReadService _stockRead = stockRead;
    private readonly IStockMovementExportService _movementExport = movementExport;
    private readonly IValidator<TransferStockDto> _transferValidator = transferValidator;

    [HttpGet("{warehouseId:int}")]
    public async Task<ActionResult<IReadOnlyList<StockDto>>> GetStocks(
        int warehouseId, CancellationToken cancellationToken)
        => Ok(await _stockRead.GetStockLevelsAsync(warehouseId, cancellationToken));

    [HttpGet("movements")]
    public async Task<ActionResult<PagedResult<StockMovementDto>>> GetMovements(
        [FromQuery] StockMovementQuery query, CancellationToken cancellationToken)
        => Ok(await _stockRead.GetMovementsAsync(query, cancellationToken));

    /// <summary>
    /// Exports the stock-movement journal as .xlsx or .csv (Stage 27). The
    /// filters and ordering match GET /api/stocks/movements; paging is ignored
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