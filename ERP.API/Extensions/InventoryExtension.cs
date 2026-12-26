using ERP.Contracts.Inventory;
using ERP.Modules.Inventory.Services;
using ERP.Modules.Inventory.Validators;
using FluentValidation;

namespace ERP.API.Extensions;

public static class InventoryExtension
{
    public static void ConfigureInventory(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<IInventoryService, InventoryService>();
        builder.Services.AddScoped<IStockMovementExportService, StockMovementExportService>();
        // Stage 31 Крок 4: warehouse/stock reads behind a contract. Purchasing
        // injects IInventoryReader instead of InventoryDbContext; the
        // in-process implementation becomes an HTTP client at Stage 32/34.
        builder.Services.AddScoped<IInventoryReader, InventoryReader>();
        // Stage 30 (Крок 5): stock write services shared by the legacy MediatR
        // handlers and the integration consumers.
        builder.Services.AddScoped<IStockReceiptService, StockReceiptService>();
        builder.Services.AddScoped<IStockReturnService, StockReturnService>();
        // Stage 31 Крок 3: one publish pattern for the Analytics read-model
        // facts (stock-level absolutes + movement records) shared by every
        // Inventory write path, plus the post-commit order-driven cascade.
        builder.Services.AddScoped<IStockFactPublisher, StockFactPublisher>();
        builder.Services.AddScoped<IOrderStockFactsPublisher, OrderStockFactsPublisher>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateWarehouseValidator>();
    }
}
