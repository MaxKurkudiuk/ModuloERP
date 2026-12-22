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
        // Stage 30 (Крок 5): stock write services shared by the legacy MediatR
        // handlers and the integration consumers.
        builder.Services.AddScoped<IStockReceiptService, StockReceiptService>();
        builder.Services.AddScoped<IStockReturnService, StockReturnService>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateWarehouseValidator>();
    }
}
