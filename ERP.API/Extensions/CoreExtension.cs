using ERP.Contracts.Core;
using ERP.Core.Messaging;
using ERP.Core.Options;
using ERP.Core.Services;

namespace ERP.API.Extensions;

public static class CoreExtension
{
    public static void ConfigureCore(this WebApplicationBuilder builder)
    {
        // Stage 23: write-side outbox plus the polling publisher. Stage 30
        // Крок 4 investigated moving IOutbox onto the bus (MassTransit EF
        // outbox) but deferred the switch to Крок 6 — see MessagingExtension
        // for the constraints; the Stage 23 journal remains the only
        // implementation in every mode.
        builder.Services.Configure<OutboxOptions>(
            builder.Configuration.GetSection(OutboxOptions.SectionName));
        builder.Services.AddScoped<IOutbox, Outbox>();

        // Stage 30 Крок 6 (decision D1): publish points hand integration
        // contracts to IEventPublisher, which journals them like any Stage 23
        // row — one format in every mode. The delivery side
        // (IOutboxContractDispatcher) is registered by ConfigureMessaging per
        // the effective Messaging:Mode, so no dispatcher registration lives
        // here.
        builder.Services.AddScoped<IEventPublisher, EventPublisher>();
        builder.Services.AddSingleton<IIntegrationEventBridge, IntegrationEventBridge>();

        // Stage 31 Крок 3: read contract over the Stage 23 journal for modules
        // that replay published facts (Analytics rebuild/reconcile/status)
        // without injecting CoreDbContext. The write path stays IOutbox.
        builder.Services.AddScoped<IIntegrationEventJournal, IntegrationEventJournal>();

        // Stage 31 Крок 4: catalog reads behind a contract. Inventory/Sales/
        // Purchasing inject ICatalogReader instead of CoreDbContext; the
        // in-process implementation becomes an HTTP client at Stage 32/34.
        builder.Services.AddScoped<ICatalogReader, CoreCatalogReader>();

        // Stage 23, Step 5: Admin listing/retry/cleanup over the same rows.
        builder.Services.AddScoped<IOutboxAdminService, OutboxAdminService>();

        // Stage 25: Admin user management (list/activate/block/unblock/role).
        builder.Services.AddScoped<IUserAdminService, UserAdminService>();

        // Register the concrete processor once and expose the same instance as
        // the hosted service, so tests and the Admin process-now endpoint can
        // call RunOnceAsync() directly.
        builder.Services.AddSingleton<OutboxProcessor>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<OutboxProcessor>());
    }
}
