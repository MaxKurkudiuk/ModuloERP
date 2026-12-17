using System.Drawing;
using System.Globalization;
using System.Text;
using ERP.Core.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Inventory.DTOs;
using ERP.Modules.Inventory.Entities;
using Microsoft.EntityFrameworkCore;
using OfficeOpenXml;
using OfficeOpenXml.Style;

namespace ERP.Modules.Inventory.Services;

/// <summary>
/// Exports the stock-movement journal as .xlsx (EPPlus) or .csv (Stage 27).
/// The query reads the write-side Inventory tables directly, so the export
/// matches the journal rows without depending on the Analytics read models.
/// </summary>
public class StockMovementExportService(
    InventoryDbContext inventoryDb,
    CoreDbContext coreDb) : IStockMovementExportService
{
    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");

    private static readonly string[] Headers =
    [
        "Дата",
        "Тип",
        "Код товару",
        "Товар",
        "Кількість",
        "Склад-джерело",
        "Склад призначення",
        "Хто створив",
        "Посилання",
    ];

    private readonly InventoryDbContext _inventoryDb = inventoryDb;
    private readonly CoreDbContext _coreDb = coreDb;

    static StockMovementExportService()
    {
        // EPPlus 8 is Polyform Noncommercial unless a commercial licence is
        // purchased. Registering the non-commercial organisation here keeps the
        // package usable; a commercial deployment must replace this call.
        ExcelPackage.License.SetNonCommercialOrganization("ModuloERP");
    }

    public async Task<byte[]> ExportMovementsAsync(
        StockMovementQuery query,
        StockMovementExportFormat format,
        CancellationToken cancellationToken = default)
    {
        var rows = await LoadRowsAsync(query, cancellationToken);

        return format switch
        {
            StockMovementExportFormat.Xlsx => BuildXlsx(rows),
            StockMovementExportFormat.Csv => BuildCsv(rows),
            _ => throw new ArgumentOutOfRangeException(
                nameof(format), format, "Непідтримуваний формат експорту."),
        };
    }

    private async Task<List<MovementExportRow>> LoadRowsAsync(
        StockMovementQuery query, CancellationToken cancellationToken)
    {
        var filtered = _inventoryDb.StockMovements.AsNoTracking().AsQueryable();

        if (query.WarehouseId.HasValue)
        {
            var warehouseId = query.WarehouseId.Value;
            // A transfer belongs to both sides' history (same rule as the journal).
            filtered = filtered.Where(m =>
                m.SourceWarehouseId == warehouseId || m.TargetWarehouseId == warehouseId);
        }

        if (query.Type.HasValue)
            filtered = filtered.Where(m => m.Type == query.Type.Value);

        if (query.FromDate.HasValue)
            filtered = filtered.Where(m => m.CreatedAt >= EnsureUtc(query.FromDate.Value));

        if (query.ToDate.HasValue)
            filtered = filtered.Where(m => m.CreatedAt <= EnsureUtc(query.ToDate.Value));

        var movements = await filtered
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Select(m => new
            {
                m.Id,
                m.Type,
                m.Quantity,
                m.CreatedBy,
                m.CreatedAt,
                m.ItemId,
                m.SourceWarehouseId,
                m.TargetWarehouseId,
                m.Reference,
            })
            .ToListAsync(cancellationToken);

        if (movements.Count == 0)
            return [];

        var warehouseIds = movements
            .SelectMany(m => new[] { m.SourceWarehouseId, m.TargetWarehouseId ?? 0 })
            .Where(id => id > 0)
            .Distinct()
            .ToList();

        var warehouses = await _inventoryDb.Warehouses
            .AsNoTracking()
            .Where(w => warehouseIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);

        var itemIds = movements.Select(m => m.ItemId).Distinct().ToList();

        var items = await _coreDb.Items
            .AsNoTracking()
            .Where(i => itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => new ItemLookup(i.Code, i.Name), cancellationToken);

        return movements
            .Select(m =>
            {
                var item = items.GetValueOrDefault(m.ItemId);
                return new MovementExportRow(
                    CreatedAt: m.CreatedAt,
                    TypeLabel: TypeLabel(m.Type),
                    ItemCode: item?.Code ?? string.Empty,
                    ItemName: item?.Name ?? string.Empty,
                    Quantity: m.Quantity,
                    SourceWarehouseName: warehouses.GetValueOrDefault(m.SourceWarehouseId, string.Empty),
                    TargetWarehouseName: m.TargetWarehouseId.HasValue
                        ? warehouses.GetValueOrDefault(m.TargetWarehouseId.Value, string.Empty)
                        : string.Empty,
                    CreatedBy: m.CreatedBy,
                    Reference: m.Reference ?? string.Empty);
            })
            .ToList();
    }

    private static byte[] BuildCsv(IReadOnlyList<MovementExportRow> rows)
    {
        var builder = new StringBuilder();
        builder.Append(string.Join(';', Headers)).Append("\r\n");

        foreach (var row in rows)
        {
            var values = new[]
            {
                row.CreatedAt.ToString("dd.MM.yyyy HH:mm", Ukrainian),
                row.TypeLabel,
                row.ItemCode,
                row.ItemName,
                row.Quantity.ToString(Ukrainian),
                row.SourceWarehouseName,
                row.TargetWarehouseName,
                row.CreatedBy,
                row.Reference,
            };

            builder.Append(string.Join(';', values.Select(EscapeCsv))).Append("\r\n");
        }

        // UTF-8 BOM: without it Excel opens Ukrainian text as mojibake.
        var preamble = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(builder.ToString());
        var result = new byte[preamble.Length + body.Length];
        preamble.CopyTo(result, 0);
        body.CopyTo(result, preamble.Length);
        return result;
    }

    private static byte[] BuildXlsx(IReadOnlyList<MovementExportRow> rows)
    {
        using var package = new ExcelPackage();
        var sheet = package.Workbook.Worksheets.Add("Рухи товарів");

        for (var column = 0; column < Headers.Length; column++)
            sheet.Cells[1, column + 1].Value = Headers[column];

        using (var header = sheet.Cells[1, 1, 1, Headers.Length])
        {
            header.Style.Font.Bold = true;
            header.Style.Font.Color.SetColor(Color.White);
            header.Style.Fill.PatternType = ExcelFillStyle.Solid;
            header.Style.Fill.BackgroundColor.SetColor(Color.FromArgb(31, 78, 121));
            header.Style.HorizontalAlignment = ExcelHorizontalAlignment.Center;
        }

        var rowIndex = 2;
        foreach (var row in rows)
        {
            sheet.Cells[rowIndex, 1].Value = row.CreatedAt;
            sheet.Cells[rowIndex, 1].Style.Numberformat.Format = "dd.mm.yyyy hh:mm";
            sheet.Cells[rowIndex, 2].Value = row.TypeLabel;
            sheet.Cells[rowIndex, 3].Value = row.ItemCode;
            sheet.Cells[rowIndex, 4].Value = row.ItemName;
            sheet.Cells[rowIndex, 5].Value = row.Quantity;
            sheet.Cells[rowIndex, 6].Value = row.SourceWarehouseName;
            sheet.Cells[rowIndex, 7].Value = row.TargetWarehouseName;
            sheet.Cells[rowIndex, 8].Value = row.CreatedBy;
            sheet.Cells[rowIndex, 9].Value = row.Reference;
            rowIndex++;
        }

        var lastRow = Math.Max(rowIndex - 1, 1);
        var range = sheet.Cells[1, 1, lastRow, Headers.Length];

        if (rows.Count > 0)
            range.AutoFilter = true;

        range.Style.VerticalAlignment = ExcelVerticalAlignment.Top;
        range.AutoFitColumns();
        sheet.Column(4).Width = Math.Max(sheet.Column(4).Width, 32);
        sheet.View.FreezePanes(2, 1);

        return package.GetAsByteArray();
    }

    private static string EscapeCsv(string value) =>
        value.IndexOfAny([';', '"', '\r', '\n']) < 0
            ? value
            : $"\"{value.Replace("\"", "\"\"")}\"";

    private static string TypeLabel(StockMovementType type) => type switch
    {
        StockMovementType.Inbound => "Оприбуткування",
        StockMovementType.Outbound => "Списання",
        StockMovementType.Transfer => "Переміщення",
        _ => type.ToString(),
    };

    // The frontend date picker sends bare local bounds ("2026-10-16T00:00:00",
    // no offset); Npgsql rejects DateTimeKind.Unspecified against timestamptz.
    private static DateTime EnsureUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private sealed record MovementExportRow(
        DateTime CreatedAt,
        string TypeLabel,
        string ItemCode,
        string ItemName,
        int Quantity,
        string SourceWarehouseName,
        string TargetWarehouseName,
        string CreatedBy,
        string Reference);

    private sealed record ItemLookup(string Code, string Name);
}
