using ERP.Core.Messaging;
using ERP.Messaging;
using ERP.Modules.Inventory.Data;
using ERP.Messaging.Options;
using ERP.Services.Inventory.Messaging;
using MassTransit;
using Microsoft.Extensions.DependencyInjection;

namespace ERP.Services.Inventory.Extensions;

/// <summary>
/// Stage 32 Крок 2: the extracted Inventory service owns its integration bus.
/// Unlike the monolith (which journals contract facts in the Stage 23 core
/// outbox and bridges them per mode), this service has no MediatR fallback for
/// foreign events, so the bus is mandatory: <c>Messaging:Mode != InProcess</c>
/// and <c>RabbitMq:Enabled</c>. Publishing goes through the MassTransit bus
/// outbox on <see cref="InventoryDbContext"/> (inventory."OutboxMessage",
/// created by the module's AddMassTransitOutbox migration) via
/// <see cref="BusEventPublisher"/>.
/// </summary>
public static class InventoryMessagingExtension
{
    public static void ConfigureInventoryMessaging(this WebApplicationBuilder builder)
    {
        var rabbitMq = builder.Configuration
            .GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>() ?? new();
        var messaging = builder.Configuration
            .GetSection(MessagingOptions.SectionName).Get<MessagingOptions>() ?? new();
        var busEnabled = messaging.Mode != MessagingMode.InProcess && rabbitMq.Enabled;
        if (!busEnabled)
        {
            throw new InvalidOperationException(
                "ERP.Services.Inventory requires the integration bus: set Messaging:Mode != InProcess and RabbitMq:Enabled=true.");
        }

        List<Action<IBusRegistrationConfigurator>> busRegistrations = [];
        if (messaging.OutboxEnabled)
        {
            // Single-context service: the bus outbox intercepts IPublishEndpoint
            // for InventoryDbContext and persists facts in the inventory schema.
            busRegistrations.Add(x => x.AddEntityFrameworkOutbox<InventoryDbContext>(o =>
            {
                o.UsePostgres(false);
                o.UseBusOutbox();
            }));
        }

        // The module's integration consumers (order cancelled / purchase order
        // received) ride the bus; their idempotency is business-level
        // (natural Reference keys), same as in the monolith.
        busRegistrations.Add(x => x.AddConsumers(typeof(ERP.Modules.Inventory.AssemblyMarker).Assembly));

        builder.Services.AddErpMessaging(builder.Configuration, busRegistrations.ToArray());
        builder.Services.AddScoped<IEventPublisher, BusEventPublisher>();
    }
}