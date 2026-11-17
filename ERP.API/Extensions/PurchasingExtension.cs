using ERP.Modules.Purchasing;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Purchasing module (Stage 20).
/// Step 1 wires validator scanning; supplier/order services and the reorder
/// background worker are added in the following steps.
/// </summary>
public static class PurchasingExtension
{
    public static void ConfigurePurchasing(this WebApplicationBuilder builder)
    {
        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
