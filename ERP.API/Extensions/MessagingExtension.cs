using ERP.API.Services;
using ERP.Core.Data;
using ERP.Messaging;
using ERP.Messaging.Options;
using ERP.Modules.Finance.Data;
using ERP.Modules.Inventory.Data;
using ERP.Modules.Purchasing.Data;
using ERP.Modules.Sales.Data;
using MassTransit;

namespace ERP.API.Extensions;

/// <summary>
/// Host-level messaging composition (Stage 30, Крок 4): feeds the per-context
/// EF outbox scaffolding into the single AddMassTransit call and registers the
/// per-context outbox status service. The plan lists Sales/Inventory/Finance/
/// Core; Purchasing is added because PurchaseOrderService publishes
/// PurchaseOrderReceived (roadmap discovery), and Finance is kept because
/// Крок 5 consumers need its inbox/outbox tables.
/// <para>
/// Deviation (documented in the plan): the bus-level interception
/// (<c>UseBusOutbox</c>) and the IOutbox→bus bridge are deferred to Крок 6.
/// MassTransit 8.5.13 collapses <c>IScopedBusContextProvider&lt;IBus&gt;</c>
/// to a single registration per bus (ReplaceScoped removes previous
/// descriptors — verified against the v8.5.13 source), so per-context publish
/// interception is impossible here; and until Крок 5 lands consumers, and
/// Крок 6 switches publishers onto ERP.Contracts, publishing legacy payloads
/// would drop side effects. The Stage 23 journal remains the only IOutbox.
/// </para>
/// <para>
/// Крок 5: the module consumer assemblies are registered with the bus
/// (AddConsumers) whenever it runs — they are consumers only, so the
/// OutboxEnabled kill-switch does not gate them. Their idempotency is
/// business-level (natural keys); MessageId-level inbox dedup lands in Крок 7.
/// </para>
/// </summary>
public static class MessagingExtension
{
    public static void ConfigureMessaging(this WebApplicationBuilder builder)
    {
        var rabbitMq = builder.Configuration
            .GetSection(RabbitMqOptions.SectionName).Get<RabbitMqOptions>() ?? new();
        var messaging = builder.Configuration
            .GetSection(MessagingOptions.SectionName).Get<MessagingOptions>() ?? new();
        var busEnabled = messaging.Mode != MessagingMode.InProcess && rabbitMq.Enabled;

        // Per-context bus outbox counters for the admin status endpoint. The
        // AddMassTransitOutbox migrations create the tables regardless of
        // Mode, so the service is registered unconditionally (zeros when the
        // bus is off).
        builder.Services.AddScoped<IBusOutboxStatusService, BusOutboxStatusService>();

        List<Action<IBusRegistrationConfigurator>> busRegistrations = [];
        if (busEnabled && messaging.OutboxEnabled)
        {
            // EF outbox scaffolding per publishing context: outbox context
            // factory, options and the inbox cleanup service (Крок 5
            // consumers). UsePostgres(false): the schema cache must stay off
            // when multiple DbContexts share a bus. UseBusOutbox is NOT
            // registered — see the class doc for the Крок 6 deferral.
            busRegistrations.Add(x => x.AddEntityFrameworkOutbox<CoreDbContext>(o => o.UsePostgres(false)));
            busRegistrations.Add(x => x.AddEntityFrameworkOutbox<SalesDbContext>(o => o.UsePostgres(false)));
            busRegistrations.Add(x => x.AddEntityFrameworkOutbox<InventoryDbContext>(o => o.UsePostgres(false)));
            busRegistrations.Add(x => x.AddEntityFrameworkOutbox<FinanceDbContext>(o => o.UsePostgres(false)));
            busRegistrations.Add(x => x.AddEntityFrameworkOutbox<PurchasingDbContext>(o => o.UsePostgres(false)));
        }

        // Stage 30 (Крок 5): the module consumers ride the bus whenever it
        // runs, independent of the outbox kill-switch (they only consume).
        // Consumer classes are module-prefixed on purpose: the kebab-case
        // formatter names an endpoint after the consumer type's simple name
        // (minus the "Consumer" suffix), so same-named consumers of different
        // modules would otherwise share one queue. MessageId-level dedup
        // (MT inbox per endpoint) lands in Крок 7; Крок 5 idempotency is
        // business-level (natural keys — see each consumer's doc).
        if (busEnabled)
        {
            busRegistrations.Add(x => x.AddConsumers(
                typeof(ERP.Modules.Inventory.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Finance.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Analytics.AssemblyMarker).Assembly,
                typeof(ERP.Modules.CRM.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Delivery.AssemblyMarker).Assembly));
        }

        builder.Services.AddErpMessaging(builder.Configuration, busRegistrations.ToArray());
    }
}
