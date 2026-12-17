using ERP.Modules.Inventory.DTOs;

namespace ERP.Modules.Inventory.Services;

/// <summary>
/// Exports the stock-movement journal (Stage 27) as a downloadable file.
/// The filters and ordering mirror <c>GET /api/stocks/movements</c>; paging
/// is ignored because an export always contains every matching row.
/// </summary>
public interface IStockMovementExportService
{
    /// <summary>
    /// Builds the journal file in memory. Returns an .xlsx workbook for
    /// <see cref="StockMovementExportFormat.Xlsx"/> or a UTF-8 (BOM) CSV for
    /// <see cref="StockMovementExportFormat.Csv"/>.
    /// </summary>
    Task<byte[]> ExportMovementsAsync(
        StockMovementQuery query,
        StockMovementExportFormat format,
        CancellationToken cancellationToken = default);
}
