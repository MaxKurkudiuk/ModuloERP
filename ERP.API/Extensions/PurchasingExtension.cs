using ERP.Modules.Purchasing;
using ERP.Modules.Purchasing.Services;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Purchasing module (Stage 20).
/// Step 2 wires suppliers; step 3 adds purchase orders; the reorder
/// background worker is wired in step 5.
/// </summary>
public static class PurchasingExtension
{
    public static void ConfigurePurchasing(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ISupplierService, SupplierService>();
        builder.Services.AddScoped<IPurchaseOrderService, PurchaseOrderService>();

        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
