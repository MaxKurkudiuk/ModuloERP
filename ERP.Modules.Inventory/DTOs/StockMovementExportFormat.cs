namespace ERP.Modules.Inventory.DTOs;

/// <summary>
/// Supported file formats for the stock-movement journal export (Stage 27).
/// </summary>
public enum StockMovementExportFormat
{
    Xlsx,
    Csv,
}

/// <summary>
/// Parses the <c>format</c> query value of <c>GET /api/stocks/movements/export</c>.
/// </summary>
public static class StockMovementExportFormats
{
    /// <summary>
    /// Accepts <c>xlsx</c> and <c>csv</c> (case-insensitive, surrounding
    /// whitespace ignored). Returns <c>false</c> for anything else so the
    /// controller can answer 400 without throwing.
    /// </summary>
    public static bool TryParse(string? value, out StockMovementExportFormat format)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "xlsx":
                format = StockMovementExportFormat.Xlsx;
                return true;
            case "csv":
                format = StockMovementExportFormat.Csv;
                return true;
            default:
                format = default;
                return false;
        }
    }
}
