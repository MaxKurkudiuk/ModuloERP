using ERP.API.Services;
using ERP.Core.Data;
using ERP.Core.Messaging;
using ERP.Messaging;
using ERP.Messaging.Admin;
using ERP.Messaging.Dispatchers;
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
/// Stage 30 Крок 6 (decision D1): the IOutbox→bus bridge lands here as the
/// contract dispatcher — the Stage 23 journal stays the single durable
/// outbox in every mode (IEventPublisher journals the contract; the
/// registration below picks the delivery side per the effective
/// Messaging:Mode). The bus-level interception (<c>UseBusOutbox</c>) remains
/// deferred: MassTransit 8.5.13 collapses
/// <c>IScopedBusContextProvider&lt;IBus&gt;</c> to a single registration per
/// bus (ReplaceScoped removes previous descriptors — verified against the
/// v8.5.13 source), so per-context publish interception is impossible until
/// the Stage 33 service extraction.
/// </para>
/// <para>
/// Крок 5: the module consumer assemblies are registered with the bus
/// (AddConsumers) whenever it runs — they are consumers only, so the
/// OutboxEnabled kill-switch does not gate them. Their idempotency is
/// business-level (natural keys); MessageId-level inbox dedup (MT inbox per
/// endpoint) is deferred to Stage 33+ — the Крок 7 consume tests pin exactly
/// the business-level contract.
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

        // Stage 30 Крок 7: admin queue/DLQ monitoring + replay/discard. Like
        // the outbox status service above, registered unconditionally - the
        // service talks to the broker on demand and surfaces connectivity
        // failures as MessagingUnavailableException (the controller maps
        // those to a 503), so an InProcess/kill-switch deployment gets an
        // honest "broker unreachable" instead of a missing-service 500.
        // Singleton: stateless, shares one HttpClient for the Management API.
        builder.Services.AddSingleton<IMessagingAdminService, MessagingAdminService>();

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
        // (MT inbox per endpoint) is deferred to Stage 33+; Крок 5
        // idempotency is business-level (natural keys — see each consumer's doc).
        if (busEnabled)
        {
            busRegistrations.Add(x => x.AddConsumers(
                typeof(ERP.Modules.Inventory.AssemblyMarker).Assembly,
                // Stage 31 Крок 2: the Sales invoice paid/voided consumers
                // (ADR 0003) close the Finance → Sales decoupling.
                typeof(ERP.Modules.Sales.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Finance.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Analytics.AssemblyMarker).Assembly,
                typeof(ERP.Modules.CRM.AssemblyMarker).Assembly,
                typeof(ERP.Modules.Delivery.AssemblyMarker).Assembly));
        }

        builder.Services.AddErpMessaging(builder.Configuration, busRegistrations.ToArray());

        // Stage 30 Крок 6 (decision D1): delivery side for contract-shaped
        // journal rows. The journal format is mode-independent; only this
        // registration branches on the effective mode. InProcess (or the
        // RabbitMq:Enabled kill-switch on top of any mode) keeps the
        // MediatR flow through the Core bridge; Broker/Dual add the bus half.
        if (!busEnabled)
        {
            builder.Services.AddScoped<IOutboxContractDispatcher, BridgeOutboxContractDispatcher>();
        }
        else if (messaging.Mode == MessagingMode.Broker)
        {
            builder.Services.AddScoped<IOutboxContractDispatcher, BusOutboxContractDispatcher>();
        }
        else
        {
            // Dual wraps the bridge dispatcher as its MediatR half.
            builder.Services.AddScoped<BridgeOutboxContractDispatcher>();
            builder.Services.AddScoped<IOutboxContractDispatcher, DualOutboxContractDispatcher>();
        }
    }
}
