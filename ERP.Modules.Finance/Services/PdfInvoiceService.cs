using System.Globalization;
using System.Text.Json;
using ERP.Modules.Finance.Data;
using ERP.Modules.Finance.Entities;
using ERP.Modules.Finance.Enums;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace ERP.Modules.Finance.Services;

/// <summary>
/// Generates a printable A4 invoice from the snapshot stored in the
/// <c>finance</c> schema (Stage 27). Read-only: the PDF mirrors the invoice as
/// it was issued, including the customer and item snapshots, so a later
/// catalog change cannot rewrite history.
/// </summary>
public class PdfInvoiceService(FinanceDbContext financeDb) : IPdfInvoiceService
{
    private static readonly CultureInfo Ukrainian = CultureInfo.GetCultureInfo("uk-UA");

    private readonly FinanceDbContext _financeDb = financeDb;

    static PdfInvoiceService()
    {
        // QuestPDF is source-available rather than MIT. The Community licence
        // covers non-commercial use of this project; a commercial deployment
        // must replace it with the purchased licence type.
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public async Task<byte[]> GenerateInvoicePdfAsync(
        int invoiceId, CancellationToken cancellationToken = default)
    {
        var invoice = await _financeDb.Invoices
            .AsNoTracking()
            .FirstOrDefaultAsync(i => i.Id == invoiceId, cancellationToken)
            ?? throw new KeyNotFoundException($"Інвойс з Id={invoiceId} не знайдено.");

        var items = await _financeDb.InvoiceItems
            .AsNoTracking()
            .Where(i => i.InvoiceId == invoiceId)
            .OrderBy(i => i.Id)
            .ToListAsync(cancellationToken);

        var customer = ReadCustomer(invoice);

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                page.Size(PageSizes.A4);
                page.Margin(36);
                page.DefaultTextStyle(x => x.FontSize(10).FontColor("#1F2933"));

                page.Header().Element(header => ComposeHeader(header, invoice));

                page.Content()
                    .PaddingVertical(18)
                    .Element(content => ComposeContent(content, invoice, items, customer));

                page.Footer().Element(ComposeFooter);
            });
        });

        return document.GeneratePdf();
    }

    private static void ComposeHeader(IContainer container, Invoice invoice)
    {
        container.Row(row =>
        {
            row.RelativeItem().Column(column =>
            {
                column.Item().Text("ModuloERP").FontSize(18).Bold().FontColor("#1F4E79");
                column.Item().Text("Система управління підприємством")
                    .FontSize(9)
                    .FontColor("#6B7280");
            });

            row.ConstantItem(250).Column(column =>
            {
                column.Item().AlignRight().Text("Рахунок-накладна").FontSize(16).Bold();
                column.Item().AlignRight().Text($"№ {invoice.Number}").FontSize(12).SemiBold();
                column.Item().AlignRight()
                    .Text($"Статус: {StatusLabel(invoice.Status)}")
                    .FontSize(9)
                    .FontColor("#4B5563");
            });
        });
    }

    private static void ComposeContent(
        IContainer container,
        Invoice invoice,
        IReadOnlyList<InvoiceItem> items,
        CustomerSnapshot customer)
    {
        container.Column(column =>
        {
            column.Spacing(16);

            column.Item().Row(row =>
            {
                row.RelativeItem().Column(info =>
                {
                    info.Item().Text("Отримувач").FontSize(9).FontColor("#6B7280");
                    info.Item().Text(customer.Name).SemiBold();
                    info.Item()
                        .Text(string.IsNullOrWhiteSpace(customer.Phone) ? "—" : customer.Phone)
                        .FontColor("#4B5563");
                });

                row.ConstantItem(280).Column(details =>
                {
                    details.Item().Element(x => ComposeMetaRow(
                        x, "Дата виставлення", invoice.IssuedAt.ToString("dd.MM.yyyy", Ukrainian)));
                    details.Item().Element(x => ComposeMetaRow(
                        x, "Сплатити до", invoice.DueAt.ToString("dd.MM.yyyy", Ukrainian)));
                    details.Item().Element(x => ComposeMetaRow(
                        x, "Валюта", invoice.Currency));
                    if (invoice.ExchangeRate != 1m)
                    {
                        details.Item().Element(x => ComposeMetaRow(
                            x,
                            "Курс",
                            $"1 {invoice.Currency} = {invoice.ExchangeRate.ToString("N4", Ukrainian)} UAH"));
                    }
                });
            });

            column.Item().Element(x => ComposeItemsTable(x, invoice, items));

            column.Item().AlignRight().Width(290).Column(totals =>
            {
                totals.Item().Element(x => ComposeTotalRow(
                    x, "Проміжний підсумок", FormatMoney(invoice.Subtotal, invoice.Currency), bold: false));
                totals.Item().Element(x => ComposeTotalRow(
                    x, "До сплати", FormatMoney(invoice.TotalAmount, invoice.Currency), bold: true));
            });
        });
    }

    private static void ComposeMetaRow(IContainer container, string label, string value)
    {
        container.Row(row =>
        {
            row.RelativeItem().Text(label).FontColor("#6B7280");
            row.ConstantItem(140).AlignRight().Text(value);
        });
    }

    private static void ComposeItemsTable(
        IContainer container, Invoice invoice, IReadOnlyList<InvoiceItem> items)
    {
        container.Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(28);
                columns.ConstantColumn(70);
                columns.RelativeColumn();
                columns.ConstantColumn(48);
                columns.ConstantColumn(82);
                columns.ConstantColumn(92);
            });

            table.Header(header =>
            {
                header.Cell().Element(HeaderCell).Text("№");
                header.Cell().Element(HeaderCell).Text("Код");
                header.Cell().Element(HeaderCell).Text("Товар");
                header.Cell().Element(HeaderCell).AlignRight().Text("К-ть");
                header.Cell().Element(HeaderCell).AlignRight().Text("Ціна");
                header.Cell().Element(HeaderCell).AlignRight().Text("Сума");
            });

            if (items.Count == 0)
            {
                table.Cell()
                    .ColumnSpan(6)
                    .Element(BodyCell)
                    .Text("Позиції відсутні")
                    .Italic()
                    .FontColor("#6B7280");
                return;
            }

            var index = 1;
            foreach (var item in items)
            {
                table.Cell().Element(BodyCell).Text(index.ToString(Ukrainian));
                table.Cell().Element(BodyCell).Text(item.ItemCode);
                table.Cell().Element(BodyCell).Text(item.ItemName);
                table.Cell().Element(BodyCell).AlignRight()
                    .Text(item.Quantity.ToString("N0", Ukrainian));
                table.Cell().Element(BodyCell).AlignRight()
                    .Text(FormatMoney(item.UnitPrice, invoice.Currency));
                table.Cell().Element(BodyCell).AlignRight()
                    .Text(FormatMoney(item.LineTotal, invoice.Currency));
                index++;
            }
        });
    }

    private static void ComposeTotalRow(
        IContainer container, string label, string value, bool bold)
    {
        container
            .BorderTop(1)
            .BorderColor("#CBD5E1")
            .PaddingVertical(4)
            .Row(row =>
            {
                var labelText = row.RelativeItem().Text(label);
                var valueText = row.ConstantItem(140).AlignRight().Text(value);

                if (bold)
                {
                    labelText.Bold().FontSize(12);
                    valueText.Bold().FontSize(12);
                }
            });
    }

    private static void ComposeFooter(IContainer container)
    {
        container.Row(row =>
        {
            row.RelativeItem()
                .Text($"Сформовано {DateTime.UtcNow.ToString("dd.MM.yyyy HH:mm", Ukrainian)} UTC")
                .FontSize(8)
                .FontColor("#9CA3AF");

            row.RelativeItem().AlignRight().Text(text =>
            {
                text.DefaultTextStyle(x => x.FontSize(8).FontColor("#9CA3AF"));
                text.Span("Сторінка ");
                text.CurrentPageNumber();
                text.Span(" з ");
                text.TotalPages();
            });
        });
    }

    private static IContainer HeaderCell(IContainer container) => container
        .Background("#EEF2F7")
        .BorderBottom(1)
        .BorderColor("#CBD5E1")
        .PaddingVertical(6)
        .PaddingHorizontal(4);

    private static IContainer BodyCell(IContainer container) => container
        .BorderBottom(1)
        .BorderColor("#E5E7EB")
        .PaddingVertical(6)
        .PaddingHorizontal(4);

    // ui-UA money formatting (25 999,50 ₴) mirrors the frontend `formatCurrency`;
    // non-UAH totals keep the ISO code, e.g. "12 999,50 USD".
    private static string FormatMoney(decimal amount, string currency)
    {
        var formatted = amount.ToString("N2", Ukrainian);
        if (string.Equals(currency, "UAH", StringComparison.OrdinalIgnoreCase))
            return $"{formatted} ₴";
        return $"{formatted} {currency}";
    }

    private static string StatusLabel(InvoiceStatus status) => status switch
    {
        InvoiceStatus.Issued => "Виставлено",
        InvoiceStatus.Paid => "Сплачено",
        InvoiceStatus.Void => "Скасовано",
        InvoiceStatus.Refunded => "Повернено",
        _ => status.ToString(),
    };

    private static CustomerSnapshot ReadCustomer(Invoice invoice)
    {
        if (!string.IsNullOrWhiteSpace(invoice.CustomerInfo))
        {
            try
            {
                using var json = JsonDocument.Parse(invoice.CustomerInfo);
                var root = json.RootElement;
                var name = ReadString(root, "name");
                var phone = ReadString(root, "phone");

                return new CustomerSnapshot(
                    string.IsNullOrWhiteSpace(name) ? invoice.CustomerName : name,
                    phone ?? string.Empty);
            }
            catch (JsonException)
            {
                // Corrupted snapshot: fall back to the denormalised name.
            }
        }

        return new CustomerSnapshot(invoice.CustomerName, string.Empty);
    }

    private static string? ReadString(JsonElement root, string property) =>
        root.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private sealed record CustomerSnapshot(string Name, string Phone);
}
