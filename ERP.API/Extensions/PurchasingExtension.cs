using ERP.Modules.Purchasing;
using ERP.Modules.Purchasing.Services;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Purchasing module (Stage 20).
/// Step 2 adds supplier services; purchase orders and the reorder
/// background worker are wired in the following steps.
/// </summary>
public static class PurchasingExtension
{
    public static void ConfigurePurchasing(this WebApplicationBuilder builder)
    {
        builder.Services.AddScoped<ISupplierService, SupplierService>();

        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
