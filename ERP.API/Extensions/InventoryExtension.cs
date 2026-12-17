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
        builder.Services.AddValidatorsFromAssemblyContaining<CreateWarehouseValidator>();
    }
}
