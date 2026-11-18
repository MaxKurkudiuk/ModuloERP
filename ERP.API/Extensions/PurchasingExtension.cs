using ERP.API.BackgroundServices;
using ERP.Modules.Purchasing;
using ERP.Modules.Purchasing.Services;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Purchasing module (Stage 20).
/// Step 2 wires suppliers, step 3 purchase orders, step 5 reorder rules and
/// the opt-in auto-reorder background worker.
/// </summary>
public static class PurchasingExtension
{
    public static void ConfigurePurchasing(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ISupplierService, SupplierService>();
        builder.Services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();
        builder.Services.AddScoped<IReorderService, ReorderService>();

        // Registered unconditionally; the worker no-ops unless
        // Purchasing:AutoReorderEnabled is true.
        builder.Services.AddHostedService<ReorderBackgroundService>();

        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
