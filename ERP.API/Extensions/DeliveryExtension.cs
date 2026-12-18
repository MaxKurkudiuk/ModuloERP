using ERP.Modules.Delivery;
using FluentValidation;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Delivery module (Stage 28).
/// Step 1 wires validators only; the delivery API services (Nova Poshta /
/// Ukrposhta typed HttpClients) and DeliveryService arrive with step 2.
/// </summary>
public static class DeliveryExtension
{
    public static void ConfigureDelivery(this WebApplicationBuilder builder)
    {
        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }
}
