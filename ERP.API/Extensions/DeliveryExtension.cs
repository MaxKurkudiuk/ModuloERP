using ERP.Modules.Delivery;
using ERP.Modules.Delivery.Options;
using ERP.Modules.Delivery.Services;
using FluentValidation;
using Microsoft.Extensions.Options;

namespace ERP.API.Extensions;

/// <summary>
/// Registration for the Delivery module (Stage 28).
/// Step 1 wired validators; step 2 adds the carrier configuration, the typed
/// Nova Poshta / Ukrposhta HttpClients and (with the service commit) the
/// delivery service itself.
/// </summary>
public static class DeliveryExtension
{
    public static void ConfigureDelivery(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<DeliveryOptions>(
            builder.Configuration.GetSection(DeliveryOptions.SectionName));

        // Typed HttpClients for the carrier APIs. Base address and timeout come
        // from configuration so integration tests can point them at a stub
        // server instead of the real carriers.
        builder.Services.AddHttpClient<INovaPoshtaApiService, NovaPoshtaApiService>((sp, client) =>
            ConfigureCarrier(client, sp.GetRequiredService<IOptions<DeliveryOptions>>().Value.NovaPoshta));

        builder.Services.AddHttpClient<IUkrposhtaApiService, UkrposhtaApiService>((sp, client) =>
            ConfigureCarrier(client, sp.GetRequiredService<IOptions<DeliveryOptions>>().Value.Ukrposhta));

        builder.Services.AddScoped<IDeliveryService, DeliveryService>();
        // Stage 30 (Крок 5): shipment status advance shared by the legacy
        // MediatR handler and the integration consumer.
        builder.Services.AddScoped<IShipmentStatusService, ShipmentStatusService>();
        builder.Services.AddValidatorsFromAssemblyContaining<AssemblyMarker>();
    }

    private static void ConfigureCarrier(HttpClient client, ProviderApiOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.BaseUrl))
        {
            var url = options.BaseUrl.EndsWith('/') ? options.BaseUrl : options.BaseUrl + "/";
            client.BaseAddress = new Uri(url);
        }

        client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds > 0 ? options.TimeoutSeconds : 10);
    }
}
